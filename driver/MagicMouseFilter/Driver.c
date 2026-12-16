/*
 * MagicMouseFilter - KMDF lower filter for the Apple Magic Mouse (Bluetooth).
 *
 * Device stack (one Bluetooth HID device):
 *
 *     HidClass + HidBth   (Windows' Bluetooth HID minidriver, FDO)
 *     MagicMouseFilter    <-- this driver (lower filter)
 *     BthEnum             (Bluetooth profile PDO, L2CAP via BRBs)
 *
 * HidBth talks to the mouse with IOCTL_INTERNAL_BTH_SUBMIT_BRB requests. We:
 *   1. watch L2CAP channel opens/closes to learn the HID control (PSM 0x11)
 *      and interrupt (PSM 0x13) channel handles;
 *   2. look at every inbound ACL transfer. Input reports look like
 *      A1 <report id> <data...>. Magic Mouse reports 0x10 (plain mouse),
 *      0x29 (MM1 multi-touch) and 0x12 (MM2) are copied to a ring buffer
 *      that the tray app reads through \\.\MagicMouseFilter;
 *   3. rewrite 0x29 into a standard 0x10 report before HidBth sees it. In
 *      multi-touch mode the mouse stops sending 0x10, and Windows would drop
 *      0x29 because the mouse's HID descriptor doesn't declare it. HidBth's
 *      receive buffers are also too small for 0x29, so inbound transfers get
 *      a large buffer of ours, and HidBth gets back the short 0x10 report.
 *      Magic Mouse 2 keeps report id 0x12 in multi-touch mode, but the report
 *      grows from 8 bytes to 14 + 8 per finger; it is cut back to the plain
 *      8-byte form;
 *   4. on request, send a SET_REPORT(Feature) on the control channel. That is
 *      how multi-touch reporting is switched on (0xD7 0x01 on MM1, 0xF1 0x02
 *      0x01 on MM2).
 *
 * The decoding mirrors the Linux driver drivers/hid/hid-magicmouse.c.
 */

#include <ntddk.h>
#include <wdf.h>
#include <initguid.h>
#include <bthdef.h>
#include <ntintsafe.h>
#include <bthguid.h>
#include <bthioctl.h>
#include <bthddi.h>
#include "Public.h"

#define MMF_TAG 'fMMg'

#ifndef ACL_TRANSFER_DIRECTION_OUT
#define ACL_TRANSFER_DIRECTION_OUT 0x00000000
#endif

#define HID_PSM_CONTROL   0x0011
#define HID_PSM_INTERRUPT 0x0013

#define HIDP_DATA_INPUT        0xA1   /* DATA | Input */
#define HIDP_SET_REPORT_FEATURE 0x53  /* SET_REPORT | Feature */

#define MM1_STD_REPORT_ID   0x10
#define MM1_TOUCH_REPORT_ID 0x29
/* MM1 report 0x10 = buttons byte, X int16, Y int16: with the 0xA1 header and the
 * id, 7 bytes. The real length is learned from the mouse's own 0x10 reports. */
#define MM1_STD_REPORT_LEN_DEFAULT 7

/* HidBth sizes its receive buffers for the reports in the HID descriptor, which
 * are much shorter than multi-touch reports (6 + 8 bytes per finger). We give
 * the Bluetooth stack this buffer instead and copy the rewritten report back. */
#define ACL_SWAP_SIZE 1024
#define MM2_REPORT_ID       0x12
/* MM2 report 0x12: plain form = id, buttons, X int16, Y int16, 2 more bytes
 * (8 bytes, 9 with the 0xA1 header). Multi-touch form = 14-byte header with
 * the same first 6 bytes, then 8 bytes per finger. */
#define MM2_PLAIN_REPORT_LEN_DEFAULT 9
#define MM2_TOUCH_HEADER_LEN 14

#define RING_SIZE 64

DRIVER_INITIALIZE DriverEntry;
EVT_WDF_DRIVER_DEVICE_ADD FilterEvtDeviceAdd;
EVT_WDF_OBJECT_CONTEXT_CLEANUP FilterEvtCleanup;
EVT_WDF_OBJECT_CONTEXT_DESTROY FilterEvtDestroy;
EVT_WDF_IO_QUEUE_IO_INTERNAL_DEVICE_CONTROL FilterEvtIoInternalDeviceControl;
EVT_WDF_REQUEST_COMPLETION_ROUTINE FilterBrbCompletion;
EVT_WDF_IO_QUEUE_IO_DEVICE_CONTROL ControlEvtIoDeviceControl;
EVT_WDF_IO_QUEUE_IO_READ ControlEvtIoRead;
EVT_WDF_FILE_CLEANUP ControlEvtFileCleanup;

typedef struct _FILTER_CONTEXT {
    WDFDEVICE Device;
    WDFIOTARGET Target;
    BTH_PROFILE_DRIVER_INTERFACE BthIf;
    BOOLEAN HaveBthIf;
    BTH_ADDR BtAddress;
    L2CAP_CHANNEL_HANDLE ControlChannel;   /* protected by g.Lock */
    L2CAP_CHANNEL_HANDLE InterruptChannel; /* protected by g.Lock */
    BOOLEAN Removing;                      /* protected by g.Lock; set in cleanup */
} FILTER_CONTEXT, *PFILTER_CONTEXT;
WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(FILTER_CONTEXT, FilterGetContext)

/* Attached to HidBth's inbound ACL requests while our buffer is in place. */
typedef struct _ACL_SWAP {
    PVOID OrigBuffer;
    PMDL OrigMdl;
    ULONG OrigSize;
    BOOLEAN Swapped;
    UCHAR Data[ACL_SWAP_SIZE];
} ACL_SWAP, *PACL_SWAP;
WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(ACL_SWAP, AclSwapGet)

typedef struct _MMF_REPORT {
    ULONG Length;
    UCHAR Data[MMF_MAX_REPORT];
} MMF_REPORT;

typedef struct _MMF_GLOBALS {
    WDFSPINLOCK Lock;          /* everything below except CountLock / FilterCount */
    WDFWAITLOCK CountLock;
    ULONG FilterCount;         /* protected by CountLock */
    WDFDEVICE ControlDevice;   /* protected by CountLock */
    WDFQUEUE ReadQueue;        /* manual queue of pending ReadFile requests; NULL while
                                * there is no control device */
    WDFDEVICE ActiveFilter;
    ULONG Flags;
    ULONG StdReportLen;        /* length of the mouse's own 0x10 reports, incl. 0xA1 header; 0 = unknown */
    ULONG Mm2ReportLen;        /* same for plain MM2 0x12 reports; 0 = unknown */
    ULONG Generation;
    ULONG ReportsSeen;
    ULONG Dropped;
    ULONG InboundCapacity;
    ULONG InboundErrors;
    ULONG LastInboundStatus;
    ULONG Rewritten;
    ULONG Head;
    ULONG Count;
    MMF_REPORT Ring[RING_SIZE];
} MMF_GLOBALS;

static MMF_GLOBALS g;

/* SYSTEM + Administrators: all access; interactively logged-on users (console or
 * Remote Desktop): read/write, because the tray app runs unelevated. Services,
 * network logons and AppContainer (sandboxed) processes get no access. The
 * device is also exclusive: one handle at a time. */
DECLARE_CONST_UNICODE_STRING(g_ControlSddl, L"D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGW;;;IU)");

/* Feature reports user mode may send to the mouse. SET_REPORT(Feature) can
 * change device settings, so only the known multi-touch switches go through.
 * Same reports as Linux hid-magicmouse.c. */
typedef struct _MMF_ALLOWED_FEATURE {
    UCHAR Length;
    UCHAR Data[3];
} MMF_ALLOWED_FEATURE;

static const MMF_ALLOWED_FEATURE g_AllowedFeatures[] = {
    { 2, { 0xD7, 0x01 } },        /* Magic Mouse 1 / Magic Trackpad 1: multi-touch on */
    { 3, { 0xF1, 0x02, 0x01 } },  /* Magic Mouse 2: multi-touch on */
};

static BOOLEAN
FeatureAllowed(_In_reads_bytes_(len) const UCHAR *report, _In_ size_t len)
{
    ULONG i;
    for (i = 0; i < RTL_NUMBER_OF(g_AllowedFeatures); i++) {
        if (len == g_AllowedFeatures[i].Length &&
            RtlCompareMemory(report, g_AllowedFeatures[i].Data, len) == len) {
            return TRUE;
        }
    }
    return FALSE;
}

static NTSTATUS ControlDeviceCreate(_In_ WDFDRIVER Driver);
static VOID DrainReads(VOID);

/* ------------------------------------------------------------------------ */
/* Driver entry                                                              */
/* ------------------------------------------------------------------------ */

NTSTATUS
DriverEntry(_In_ PDRIVER_OBJECT DriverObject, _In_ PUNICODE_STRING RegistryPath)
{
    WDF_DRIVER_CONFIG config;
    WDFDRIVER driver;
    NTSTATUS status;

    RtlZeroMemory(&g, sizeof(g));
    g.Flags = MMF_DEFAULT_FLAGS;

    WDF_DRIVER_CONFIG_INIT(&config, FilterEvtDeviceAdd);
    status = WdfDriverCreate(DriverObject, RegistryPath, WDF_NO_OBJECT_ATTRIBUTES, &config, &driver);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    status = WdfSpinLockCreate(WDF_NO_OBJECT_ATTRIBUTES, &g.Lock);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    return WdfWaitLockCreate(WDF_NO_OBJECT_ATTRIBUTES, &g.CountLock);
}

/* ------------------------------------------------------------------------ */
/* Filter device                                                             */
/* ------------------------------------------------------------------------ */

NTSTATUS
FilterEvtDeviceAdd(_In_ WDFDRIVER Driver, _Inout_ PWDFDEVICE_INIT DeviceInit)
{
    WDF_OBJECT_ATTRIBUTES attributes;
    WDF_IO_QUEUE_CONFIG queueConfig;
    WDFDEVICE device;
    PFILTER_CONTEXT ctx;
    NTSTATUS status;

    WdfFdoInitSetFilter(DeviceInit);

    /* Room in every request for swapping HidBth's receive buffer (see ACL_SWAP). */
    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, ACL_SWAP);
    WdfDeviceInitSetRequestAttributes(DeviceInit, &attributes);

    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, FILTER_CONTEXT);
    attributes.EvtCleanupCallback = FilterEvtCleanup;
    attributes.EvtDestroyCallback = FilterEvtDestroy;

    status = WdfDeviceCreate(&DeviceInit, &attributes, &device);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    ctx = FilterGetContext(device);
    ctx->Device = device;
    ctx->Target = WdfDeviceGetIoTarget(device);

    /* Profile driver interface: BRB allocation for the SET_REPORT we send. */
    status = WdfFdoQueryForInterface(device,
                                     &GUID_BTHDDI_PROFILE_DRIVER_INTERFACE,
                                     (PINTERFACE)&ctx->BthIf,
                                     sizeof(ctx->BthIf),
                                     BTHDDI_PROFILE_DRIVER_INTERFACE_VERSION_FOR_QI,
                                     NULL);
    ctx->HaveBthIf = NT_SUCCESS(status);
    /* Not fatal: without it we only lose the ability to enable multi-touch. */

    /* Everything except internal IOCTLs is forwarded automatically by KMDF. */
    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&queueConfig, WdfIoQueueDispatchParallel);
    queueConfig.EvtIoInternalDeviceControl = FilterEvtIoInternalDeviceControl;
    queueConfig.PowerManaged = WdfFalse;

    status = WdfIoQueueCreate(device, &queueConfig, WDF_NO_OBJECT_ATTRIBUTES, WDF_NO_HANDLE);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    WdfWaitLockAcquire(g.CountLock, NULL);
    if (g.FilterCount == 0) {
        status = ControlDeviceCreate(Driver);
    }
    if (NT_SUCCESS(status)) {
        g.FilterCount++;
    }
    WdfWaitLockRelease(g.CountLock);

    /* A missing control device only disables the app; the mouse keeps working. */
    return STATUS_SUCCESS;
}

VOID
FilterEvtCleanup(_In_ WDFOBJECT Object)
{
    WDFDEVICE device = (WDFDEVICE)Object;
    PFILTER_CONTEXT ctx = FilterGetContext(device);
    WDFDEVICE controlToDelete = NULL;

    WdfSpinLockAcquire(g.Lock);
    if (g.ActiveFilter == device) {
        g.ActiveFilter = NULL;
    }
    ctx->ControlChannel = NULL;
    ctx->InterruptChannel = NULL;
    ctx->Removing = TRUE;    /* no new SET_FEATURE sends through this device */
    WdfSpinLockRelease(g.Lock);

    /* The Bluetooth interface is released in FilterEvtDestroy, once nothing
     * (e.g. a SET_FEATURE in flight holding a reference) can still use it. */

    WdfWaitLockAcquire(g.CountLock, NULL);
    if (g.FilterCount > 0 && --g.FilterCount == 0) {
        controlToDelete = g.ControlDevice;
        g.ControlDevice = NULL;
        WdfSpinLockAcquire(g.Lock);
        g.ReadQueue = NULL;  /* deleted with the control device */
        WdfSpinLockRelease(g.Lock);
    }
    WdfWaitLockRelease(g.CountLock);

    if (controlToDelete != NULL) {
        WdfObjectDelete(controlToDelete);
    }
}

VOID
FilterEvtDestroy(_In_ WDFOBJECT Object)
{
    PFILTER_CONTEXT ctx = FilterGetContext((WDFDEVICE)Object);

    if (ctx->HaveBthIf && ctx->BthIf.Interface.InterfaceDereference != NULL) {
        ctx->BthIf.Interface.InterfaceDereference(ctx->BthIf.Interface.Context);
        ctx->HaveBthIf = FALSE;
    }
}

/* Record a channel handle. Caller holds g.Lock. */
static VOID
SetChannelLocked(_In_ PFILTER_CONTEXT ctx, _In_ L2CAP_CHANNEL_HANDLE handle, _In_ BOOLEAN isInterrupt)
{
    if (isInterrupt) {
        if (ctx->InterruptChannel == handle) {
            return;
        }
        if (ctx->ControlChannel == handle) {
            ctx->ControlChannel = NULL;   /* an earlier guess was wrong */
        }
        ctx->InterruptChannel = handle;
        g.ActiveFilter = ctx->Device;
        g.Generation++;                   /* tells the app to (re)enable multi-touch */
        g.ReportsSeen = 0;
        g.Count = 0;
    } else {
        if (ctx->ControlChannel == handle || ctx->InterruptChannel == handle) {
            return;
        }
        ctx->ControlChannel = handle;
    }
}

/* A channel was opened (classic or enhanced L2CAP open, or its response). */
static VOID
FilterRememberChannel(_In_ PFILTER_CONTEXT ctx,
                      _In_ L2CAP_CHANNEL_HANDLE handle,
                      _In_ USHORT psm,
                      _In_ BTH_ADDR addr)
{
    WdfSpinLockAcquire(g.Lock);
    if (addr != 0) {
        ctx->BtAddress = addr;
    }
    /* HID opens the control channel before the interrupt channel, so when the
     * PSM isn't filled in (response BRBs share it with Response), use the order. */
    if (psm == HID_PSM_CONTROL || (psm != HID_PSM_INTERRUPT && ctx->ControlChannel == NULL)) {
        SetChannelLocked(ctx, handle, FALSE);
    } else {
        SetChannelLocked(ctx, handle, TRUE);
    }
    WdfSpinLockRelease(g.Lock);
}

/*
 * Learn channels from the HIDP header of the traffic itself, in case the
 * channels were opened in a way we didn't see:
 *   DATA|Input (0xA1) only travels on the interrupt channel;
 *   HANDSHAKE (0x0), HID_CONTROL (0x1), GET/SET_REPORT (0x4/0x5),
 *   GET/SET_PROTOCOL (0x6/0x7) and SET_IDLE (0x9) only on the control channel.
 */
static VOID
FilterLearnFromTraffic(_In_ PFILTER_CONTEXT ctx, _In_ L2CAP_CHANNEL_HANDLE handle,
                       _In_ BTH_ADDR addr, _In_ UCHAR header)
{
    UCHAR type = (UCHAR)(header >> 4);

    if (handle == NULL) {
        return;
    }
    /* Channels learned from traffic (no open seen) still need the address
     * for the BRB we send; every ACL transfer carries it. */
    if (addr != 0) {
        WdfSpinLockAcquire(g.Lock);
        ctx->BtAddress = addr;
        WdfSpinLockRelease(g.Lock);
    }
    if (header == HIDP_DATA_INPUT) {
        WdfSpinLockAcquire(g.Lock);
        SetChannelLocked(ctx, handle, TRUE);
        WdfSpinLockRelease(g.Lock);
    } else if (type == 0x0 || type == 0x1 || type == 0x4 || type == 0x5 ||
               type == 0x6 || type == 0x7 || type == 0x9) {
        WdfSpinLockAcquire(g.Lock);
        SetChannelLocked(ctx, handle, FALSE);
        WdfSpinLockRelease(g.Lock);
    }
}

static PUCHAR
AclBuffer(_In_ struct _BRB_L2CA_ACL_TRANSFER *t)
{
    if (t->Buffer != NULL) {
        return (PUCHAR)t->Buffer;
    }
    if (t->BufferMDL != NULL) {
        return (PUCHAR)MmGetSystemAddressForMdlSafe(t->BufferMDL, NormalPagePriority | MdlMappingNoExecute);
    }
    return NULL;
}

static VOID
FilterForgetChannel(_In_ PFILTER_CONTEXT ctx, _In_ L2CAP_CHANNEL_HANDLE handle)
{
    if (handle == NULL) {
        return;
    }
    WdfSpinLockAcquire(g.Lock);
    if (ctx->ControlChannel == handle) {
        ctx->ControlChannel = NULL;
    }
    if (ctx->InterruptChannel == handle) {
        ctx->InterruptChannel = NULL;
    }
    WdfSpinLockRelease(g.Lock);
}

/* Queue a copy of an input report (starting at the report id) for user mode. */
static VOID
RingPush(_In_reads_bytes_(len) const UCHAR *data, _In_ ULONG len)
{
    MMF_REPORT *slot;

    if (len > MMF_MAX_REPORT) {
        len = MMF_MAX_REPORT;
    }

    WdfSpinLockAcquire(g.Lock);
    if (g.Count == RING_SIZE) {
        /* Overwrite the oldest report: fresh touch data matters more. */
        g.Head = (g.Head + 1) % RING_SIZE;
        g.Count--;
        g.Dropped++;
    }
    slot = &g.Ring[(g.Head + g.Count) % RING_SIZE];
    slot->Length = len;
    RtlCopyMemory(slot->Data, data, len);
    g.Count++;
    g.ReportsSeen++;
    WdfSpinLockRelease(g.Lock);
}

/*
 * Examine (and maybe rewrite) one inbound L2CAP transfer.
 * Returns the new payload length if it was rewritten, 0 otherwise.
 */
static ULONG
FilterProcessInbound(_In_ PFILTER_CONTEXT ctx, _Inout_updates_bytes_(capacity) PUCHAR buf,
                     _In_ ULONG len, _In_ ULONG capacity)
{
    ULONG stdLen;
    ULONG mm2Len;
    ULONG flags;
    UCHAR id;

    if (len < 2 || buf[0] != HIDP_DATA_INPUT) {
        return 0;
    }
    id = buf[1];
    if (id != MM1_STD_REPORT_ID && id != MM1_TOUCH_REPORT_ID && id != MM2_REPORT_ID) {
        return 0;
    }

    WdfSpinLockAcquire(g.Lock);
    flags = g.Flags;
    if (id == MM1_STD_REPORT_ID && len >= 7 && len <= 16) {
        g.StdReportLen = len;   /* learn the real length before multi-touch is enabled */
    }
    if (id == MM2_REPORT_ID && len >= 1 + 6 && len < 1 + MM2_TOUCH_HEADER_LEN) {
        g.Mm2ReportLen = len;   /* plain 0x12, before multi-touch is enabled */
    }
    stdLen = g.StdReportLen != 0 ? g.StdReportLen : MM1_STD_REPORT_LEN_DEFAULT;
    mm2Len = g.Mm2ReportLen != 0 ? g.Mm2ReportLen : MM2_PLAIN_REPORT_LEN_DEFAULT;
    if (g.ActiveFilter == NULL) {
        g.ActiveFilter = ctx->Device;
    }
    WdfSpinLockRelease(g.Lock);

    RingPush(buf + 1, len - 1);

    if (id == MM1_TOUCH_REPORT_ID && len >= 1 + 6) {
        /* data[0]=0x29, data[1]=dx low 8, data[2]=dy low 8,
         * data[3]: bit0 left, bit1 right, bits2-3 dx high, bits4-5 dy high. */
        const UCHAR *d = buf + 1;
        LONG dx = (LONG)(((ULONG)(d[3] & 0x0C) << 28) | ((ULONG)d[1] << 22)) >> 22;
        LONG dy = (LONG)(((ULONG)(d[3] & 0x30) << 26) | ((ULONG)d[2] << 22)) >> 22;
        if (!(flags & MMF_FLAG_TRANSLATE)) {
            dx = dy = 0;   /* the app moves the cursor */
        }
        UCHAR buttons = (flags & MMF_FLAG_SUPPRESS_BUTTONS) ? 0 : (UCHAR)(d[3] & 0x03);

        /* Standard MM1 report 0x10: buttons(2 bits + pad), X int16, Y int16. */
        buf[1] = MM1_STD_REPORT_ID;
        buf[2] = buttons;
        buf[3] = (UCHAR)(dx & 0xFF);
        buf[4] = (UCHAR)((dx >> 8) & 0xFF);
        buf[5] = (UCHAR)(dy & 0xFF);
        buf[6] = (UCHAR)((dy >> 8) & 0xFF);
        if (stdLen > capacity) {
            stdLen = 7;
        }
        if (stdLen > 7) {
            RtlZeroMemory(buf + 7, stdLen - 7);
        }
        InterlockedIncrement((volatile LONG *)&g.Rewritten);
        return stdLen;
    }

    if (id == MM2_REPORT_ID && len >= 1 + 6) {
        /* data[0]=0x12, data[1] buttons (bit0 left, bit1 right),
         * data[2..3] dx int16, data[4..5] dy int16. Same in both forms. */
        BOOLEAN touch = len >= 1 + MM2_TOUCH_HEADER_LEN;
        if (flags & MMF_FLAG_SUPPRESS_BUTTONS) {
            buf[2] &= (UCHAR)~0x03;
        }
        if (!touch) {
            return 0;   /* plain report: Windows understands it */
        }
        if (!(flags & MMF_FLAG_TRANSLATE)) {
            RtlZeroMemory(buf + 3, 4);   /* the app moves the cursor */
        }
        if (mm2Len > capacity) {
            mm2Len = 1 + 6;
        }
        if (mm2Len > 1 + 6) {
            RtlZeroMemory(buf + 7, mm2Len - 7);
        }
        InterlockedIncrement((volatile LONG *)&g.Rewritten);
        return mm2Len;
    }

    if (id == MM1_STD_REPORT_ID && (flags & MMF_FLAG_SUPPRESS_BUTTONS) && len >= 3) {
        buf[2] &= (UCHAR)~0x03;
    }
    return 0;
}

/* Put our big buffer into an inbound transfer from HidBth. Returns TRUE if swapped. */
static BOOLEAN
AclSwapBegin(_In_ WDFREQUEST Request, _Inout_ struct _BRB_L2CA_ACL_TRANSFER *t)
{
    PACL_SWAP sw = AclSwapGet(Request);   /* every request has one (WdfDeviceInitSetRequestAttributes) */

    if (sw == NULL) {
        return FALSE;
    }
    sw->OrigBuffer = t->Buffer;
    sw->OrigMdl = t->BufferMDL;
    sw->OrigSize = t->BufferSize;
    sw->Swapped = TRUE;
    g.InboundCapacity = t->BufferSize;

    t->Buffer = sw->Data;
    t->BufferMDL = NULL;
    t->BufferSize = ACL_SWAP_SIZE;
    t->RemainingBufferSize = 0;
    return TRUE;
}

/* Process what arrived in our buffer, then hand HidBth its own buffer back with
 * a report that fits in it. */
static VOID
AclSwapComplete(_In_ PFILTER_CONTEXT ctx, _Inout_ struct _BRB_L2CA_ACL_TRANSFER *t,
                _Inout_ PACL_SWAP sw, _In_ BOOLEAN ok)
{
    ULONG len = ok ? t->BufferSize : 0;
    ULONG outLen = len;
    PUCHAR dst;

    if (len > ACL_SWAP_SIZE) {
        len = outLen = ACL_SWAP_SIZE;
    }
    if (len > 0) {
        ULONG newLen;
        FilterLearnFromTraffic(ctx, t->ChannelHandle, t->BtAddress, sw->Data[0]);
        newLen = FilterProcessInbound(ctx, sw->Data, len, ACL_SWAP_SIZE);
        if (newLen != 0) {
            outLen = newLen;
        }
        DrainReads();
    }

    t->Buffer = sw->OrigBuffer;
    t->BufferMDL = sw->OrigMdl;
    sw->Swapped = FALSE;
    if (outLen > sw->OrigSize) {
        outLen = sw->OrigSize;   /* only unknown long reports; HidBth couldn't take them anyway */
    }
    dst = AclBuffer(t);
    if (dst == NULL) {
        outLen = 0;
    } else if (outLen > 0) {
        RtlCopyMemory(dst, sw->Data, outLen);
    }
    t->BufferSize = outLen;
    t->RemainingBufferSize = sw->OrigSize - outLen;
}

VOID
FilterBrbCompletion(_In_ WDFREQUEST Request,
                    _In_ WDFIOTARGET Target,
                    _In_ PWDF_REQUEST_COMPLETION_PARAMS Params,
                    _In_ WDFCONTEXT Context)
{
    BRB_HEADER *hdr = (BRB_HEADER *)Context;
    PFILTER_CONTEXT ctx = FilterGetContext(WdfIoTargetGetDevice(Target));
    NTSTATUS status = Params->IoStatus.Status;
    PACL_SWAP sw = AclSwapGet(Request);
    BOOLEAN swapped = (sw != NULL && sw->Swapped);

    if (hdr != NULL && hdr->Type == BRB_L2CA_ACL_TRANSFER &&
        (((struct _BRB_L2CA_ACL_TRANSFER *)hdr)->TransferFlags & ACL_TRANSFER_DIRECTION_IN)) {
        if (!NT_SUCCESS(status)) {
            InterlockedIncrement((volatile LONG *)&g.InboundErrors);
            g.LastInboundStatus = (ULONG)status;
        }
        if (swapped) {
            AclSwapComplete(ctx, (struct _BRB_L2CA_ACL_TRANSFER *)hdr, sw, NT_SUCCESS(status));
        }
    }

    if (NT_SUCCESS(status) && hdr != NULL) {
        switch (hdr->Type) {
        case BRB_L2CA_OPEN_CHANNEL:
        case BRB_L2CA_OPEN_CHANNEL_RESPONSE: {
            struct _BRB_L2CA_OPEN_CHANNEL *oc = (struct _BRB_L2CA_OPEN_CHANNEL *)hdr;
            if (oc->ChannelHandle != NULL &&
                (hdr->Type == BRB_L2CA_OPEN_CHANNEL || oc->Response == CONNECT_RSP_RESULT_SUCCESS)) {
                FilterRememberChannel(ctx, oc->ChannelHandle, oc->Psm, oc->BtAddress);
            }
            break;
        }
        case BRB_L2CA_OPEN_ENHANCED_CHANNEL:
        case BRB_L2CA_OPEN_ENHANCED_CHANNEL_RESPONSE: {
            /* Used by the HID stack since Windows 8; same leading fields. */
            struct _BRB_L2CA_OPEN_ENHANCED_CHANNEL *oc = (struct _BRB_L2CA_OPEN_ENHANCED_CHANNEL *)hdr;
            if (oc->ChannelHandle != NULL &&
                (hdr->Type == BRB_L2CA_OPEN_ENHANCED_CHANNEL || oc->Response == CONNECT_RSP_RESULT_SUCCESS)) {
                FilterRememberChannel(ctx, oc->ChannelHandle, oc->Psm, oc->BtAddress);
            }
            break;
        }
        case BRB_L2CA_ACL_TRANSFER: {
            struct _BRB_L2CA_ACL_TRANSFER *t = (struct _BRB_L2CA_ACL_TRANSFER *)hdr;
            if ((t->TransferFlags & ACL_TRANSFER_DIRECTION_IN) && !swapped) {
                /* bthddi.h: on completion BufferSize holds the bytes actually
                 * read; RemainingBufferSize the unused part of the buffer. */
                ULONG len = t->BufferSize;
                ULONG capacity = len + t->RemainingBufferSize;
                PUCHAR buf = AclBuffer(t);
                if (buf != NULL && len > 0) {
                    ULONG newLen;
                    FilterLearnFromTraffic(ctx, t->ChannelHandle, t->BtAddress, buf[0]);
                    newLen = FilterProcessInbound(ctx, buf, len, capacity);
                    if (newLen != 0 && newLen != len && newLen <= capacity) {
                        t->RemainingBufferSize = capacity - newLen;
                        t->BufferSize = newLen;
                    }
                    DrainReads();
                }
            }
            break;
        }
        default:
            break;
        }
    }

    WdfRequestComplete(Request, status);
}

VOID
FilterEvtIoInternalDeviceControl(_In_ WDFQUEUE Queue,
                                 _In_ WDFREQUEST Request,
                                 _In_ size_t OutputBufferLength,
                                 _In_ size_t InputBufferLength,
                                 _In_ ULONG IoControlCode)
{
    WDFDEVICE device = WdfIoQueueGetDevice(Queue);
    PFILTER_CONTEXT ctx = FilterGetContext(device);
    BRB_HEADER *hdr = NULL;
    BOOLEAN watch = FALSE;

    UNREFERENCED_PARAMETER(OutputBufferLength);
    UNREFERENCED_PARAMETER(InputBufferLength);

    if (IoControlCode == IOCTL_INTERNAL_BTH_SUBMIT_BRB) {
        PIRP irp = WdfRequestWdmGetIrp(Request);
        hdr = (BRB_HEADER *)IoGetCurrentIrpStackLocation(irp)->Parameters.Others.Argument1;
        if (hdr != NULL) {
            switch (hdr->Type) {
            case BRB_L2CA_OPEN_CHANNEL:
            case BRB_L2CA_OPEN_CHANNEL_RESPONSE:
            case BRB_L2CA_OPEN_ENHANCED_CHANNEL:
            case BRB_L2CA_OPEN_ENHANCED_CHANNEL_RESPONSE:
                watch = TRUE;
                break;
            case BRB_L2CA_ACL_TRANSFER: {
                struct _BRB_L2CA_ACL_TRANSFER *t = (struct _BRB_L2CA_ACL_TRANSFER *)hdr;
                if (t->TransferFlags & ACL_TRANSFER_DIRECTION_IN) {
                    watch = TRUE;   /* data arrives on completion */
                    PACL_SWAP sw = AclSwapGet(Request);
                    if (sw != NULL) {
                        sw->Swapped = FALSE;   /* request objects can be recycled */
                    }
                    if (t->BufferSize < ACL_SWAP_SIZE) {
                        (VOID)AclSwapBegin(Request, t);
                    }
                } else if (t->BufferSize > 0) {
                    PUCHAR buf = AclBuffer(t);
                    if (buf != NULL) {
                        FilterLearnFromTraffic(ctx, t->ChannelHandle, t->BtAddress, buf[0]);
                    }
                }
                break;
            }
            case BRB_L2CA_CLOSE_CHANNEL:
                FilterForgetChannel(ctx, ((struct _BRB_L2CA_CLOSE_CHANNEL *)hdr)->ChannelHandle);
                break;
            default:
                break;
            }
        }
    }

    if (watch) {
        WdfRequestFormatRequestUsingCurrentType(Request);
        WdfRequestSetCompletionRoutine(Request, FilterBrbCompletion, hdr);
        if (!WdfRequestSend(Request, ctx->Target, WDF_NO_SEND_OPTIONS)) {
            PACL_SWAP sw = AclSwapGet(Request);
            if (sw != NULL && sw->Swapped) {
                AclSwapComplete(ctx, (struct _BRB_L2CA_ACL_TRANSFER *)hdr, sw, FALSE);
            }
            WdfRequestComplete(Request, WdfRequestGetStatus(Request));
        }
    } else {
        WDF_REQUEST_SEND_OPTIONS options;
        WDF_REQUEST_SEND_OPTIONS_INIT(&options, WDF_REQUEST_SEND_OPTION_SEND_AND_FORGET);
        if (!WdfRequestSend(Request, ctx->Target, &options)) {
            WdfRequestComplete(Request, WdfRequestGetStatus(Request));
        }
    }
}

/* Send HIDP SET_REPORT(Feature) <report> on the control channel. PASSIVE_LEVEL. */
static NTSTATUS
FilterSendSetFeature(_In_ WDFDEVICE device, _In_reads_bytes_(len) const UCHAR *report, _In_ size_t len)
{
    PFILTER_CONTEXT ctx = FilterGetContext(device);
    struct _BRB_L2CA_ACL_TRANSFER *brb = NULL;
    L2CAP_CHANNEL_HANDLE channel;
    BTH_ADDR addr;
    PUCHAR payload;
    WDFMEMORY payloadMemory = NULL;
    WDFREQUEST request = NULL;
    WDFMEMORY memory = NULL;
    WDF_OBJECT_ATTRIBUTES attributes;
    WDF_REQUEST_SEND_OPTIONS options;
    NTSTATUS status;

    PAGED_CODE();

    if (len == 0 || len > 64) {
        return STATUS_INVALID_PARAMETER;
    }
    if (!ctx->HaveBthIf) {
        return STATUS_NOT_SUPPORTED;
    }

    WdfSpinLockAcquire(g.Lock);
    channel = ctx->ControlChannel;
    addr = ctx->BtAddress;
    if (ctx->Removing) {
        channel = NULL;
    }
    WdfSpinLockRelease(g.Lock);
    if (channel == NULL) {
        return STATUS_DEVICE_NOT_CONNECTED;
    }
    if (addr == 0) {
        return STATUS_INVALID_ADDRESS;   /* distinct from bthport's INVALID_PARAMETER */
    }

    status = WdfMemoryCreate(WDF_NO_OBJECT_ATTRIBUTES, NonPagedPoolNx, MMF_TAG, len + 1,
                             &payloadMemory, (PVOID *)&payload);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    payload[0] = HIDP_SET_REPORT_FEATURE;
    RtlCopyMemory(payload + 1, report, len);

    brb = (struct _BRB_L2CA_ACL_TRANSFER *)ctx->BthIf.BthAllocateBrb(BRB_L2CA_ACL_TRANSFER, MMF_TAG);
    if (brb == NULL) {
        status = STATUS_INSUFFICIENT_RESOURCES;
        goto exit;
    }
    brb->BtAddress = addr;
    brb->ChannelHandle = channel;
    brb->TransferFlags = ACL_TRANSFER_DIRECTION_OUT;
    brb->BufferSize = (ULONG)(len + 1);
    brb->Buffer = payload;
    brb->BufferMDL = NULL;

    WDF_OBJECT_ATTRIBUTES_INIT(&attributes);
    attributes.ParentObject = device;
    status = WdfRequestCreate(&attributes, ctx->Target, &request);
    if (!NT_SUCCESS(status)) {
        goto exit;
    }

    status = WdfMemoryCreatePreallocated(WDF_NO_OBJECT_ATTRIBUTES, brb, sizeof(*brb), &memory);
    if (!NT_SUCCESS(status)) {
        goto exit;
    }

    status = WdfIoTargetFormatRequestForInternalIoctlOthers(ctx->Target, request,
                                                            IOCTL_INTERNAL_BTH_SUBMIT_BRB,
                                                            memory, NULL, NULL, NULL, NULL, NULL);
    if (!NT_SUCCESS(status)) {
        goto exit;
    }

    WDF_REQUEST_SEND_OPTIONS_INIT(&options, WDF_REQUEST_SEND_OPTION_SYNCHRONOUS | WDF_REQUEST_SEND_OPTION_TIMEOUT);
    WDF_REQUEST_SEND_OPTIONS_SET_TIMEOUT(&options, WDF_REL_TIMEOUT_IN_SEC(3));
    /* Synchronous send: the final status is in the request either way. */
    (VOID)WdfRequestSend(request, ctx->Target, &options);
    status = WdfRequestGetStatus(request);

exit:
    if (request != NULL) {
        WdfObjectDelete(request);
    }
    if (memory != NULL) {
        WdfObjectDelete(memory);
    }
    if (brb != NULL) {
        ctx->BthIf.BthFreeBrb((PBRB)brb);
    }
    WdfObjectDelete(payloadMemory);
    return status;
}

/* ------------------------------------------------------------------------ */
/* Control device (\\.\MagicMouseFilter) used by the tray app                */
/* ------------------------------------------------------------------------ */

static NTSTATUS
ControlDeviceCreate(_In_ WDFDRIVER Driver)
{
    DECLARE_CONST_UNICODE_STRING(name, MMF_DEVICE_NAME);
    DECLARE_CONST_UNICODE_STRING(link, MMF_SYMLINK_NAME);
    PWDFDEVICE_INIT init;
    WDF_OBJECT_ATTRIBUTES attributes;
    WDF_FILEOBJECT_CONFIG fileConfig;
    WDF_IO_QUEUE_CONFIG queueConfig;
    WDFDEVICE control;
    WDFQUEUE readQueue;
    NTSTATUS status;

    init = WdfControlDeviceInitAllocate(Driver, &g_ControlSddl);
    if (init == NULL) {
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    WdfDeviceInitSetExclusive(init, TRUE);
    WdfDeviceInitSetIoType(init, WdfDeviceIoBuffered);

    status = WdfDeviceInitAssignName(init, &name);
    if (!NT_SUCCESS(status)) {
        WdfDeviceInitFree(init);
        return status;
    }

    WDF_FILEOBJECT_CONFIG_INIT(&fileConfig, WDF_NO_EVENT_CALLBACK, WDF_NO_EVENT_CALLBACK, ControlEvtFileCleanup);
    WdfDeviceInitSetFileObjectConfig(init, &fileConfig, WDF_NO_OBJECT_ATTRIBUTES);

    WDF_OBJECT_ATTRIBUTES_INIT(&attributes);
    attributes.ExecutionLevel = WdfExecutionLevelPassive;

    status = WdfDeviceCreate(&init, &attributes, &control);
    if (!NT_SUCCESS(status)) {
        if (init != NULL) {
            WdfDeviceInitFree(init);
        }
        return status;
    }

    status = WdfDeviceCreateSymbolicLink(control, &link);
    if (!NT_SUCCESS(status)) {
        goto fail;
    }

    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&queueConfig, WdfIoQueueDispatchSequential);
    queueConfig.EvtIoDeviceControl = ControlEvtIoDeviceControl;
    queueConfig.EvtIoRead = ControlEvtIoRead;
    status = WdfIoQueueCreate(control, &queueConfig, WDF_NO_OBJECT_ATTRIBUTES, WDF_NO_HANDLE);
    if (!NT_SUCCESS(status)) {
        goto fail;
    }

    WDF_IO_QUEUE_CONFIG_INIT(&queueConfig, WdfIoQueueDispatchManual);
    status = WdfIoQueueCreate(control, &queueConfig, WDF_NO_OBJECT_ATTRIBUTES, &readQueue);
    if (!NT_SUCCESS(status)) {
        goto fail;
    }

    WdfControlFinishInitializing(control);
    g.ControlDevice = control;
    WdfSpinLockAcquire(g.Lock);
    g.ReadQueue = readQueue;
    WdfSpinLockRelease(g.Lock);
    return STATUS_SUCCESS;

fail:
    WdfObjectDelete(control);
    return status;
}

/* Complete pending reads with queued reports. Callable at <= DISPATCH_LEVEL. */
static VOID
DrainReads(VOID)
{
    for (;;) {
        WDFREQUEST request;
        MMF_REPORT report;
        PVOID out;
        size_t outLen;
        NTSTATUS status;

        WdfSpinLockAcquire(g.Lock);
        if (g.Count == 0 || g.ReadQueue == NULL ||
            !NT_SUCCESS(WdfIoQueueRetrieveNextRequest(g.ReadQueue, &request))) {
            WdfSpinLockRelease(g.Lock);
            return;
        }
        report = g.Ring[g.Head];
        g.Head = (g.Head + 1) % RING_SIZE;
        g.Count--;
        WdfSpinLockRelease(g.Lock);

        status = WdfRequestRetrieveOutputBuffer(request, report.Length, &out, &outLen);
        if (NT_SUCCESS(status)) {
            RtlCopyMemory(out, report.Data, report.Length);
            WdfRequestCompleteWithInformation(request, STATUS_SUCCESS, report.Length);
        } else {
            WdfRequestComplete(request, status);
        }
    }
}

VOID
ControlEvtIoRead(_In_ WDFQUEUE Queue, _In_ WDFREQUEST Request, _In_ size_t Length)
{
    NTSTATUS status;
    WDFQUEUE readQueue;

    UNREFERENCED_PARAMETER(Queue);

    if (Length < MMF_MAX_REPORT) {
        WdfRequestComplete(Request, STATUS_BUFFER_TOO_SMALL);
        return;
    }
    WdfSpinLockAcquire(g.Lock);
    readQueue = g.ReadQueue;
    WdfSpinLockRelease(g.Lock);
    if (readQueue == NULL) {
        WdfRequestComplete(Request, STATUS_DEVICE_NOT_CONNECTED);
        return;
    }
    status = WdfRequestForwardToIoQueue(Request, readQueue);
    if (!NT_SUCCESS(status)) {
        WdfRequestComplete(Request, status);
        return;
    }
    DrainReads();
}

VOID
ControlEvtIoDeviceControl(_In_ WDFQUEUE Queue,
                          _In_ WDFREQUEST Request,
                          _In_ size_t OutputBufferLength,
                          _In_ size_t InputBufferLength,
                          _In_ ULONG IoControlCode)
{
    NTSTATUS status = STATUS_INVALID_DEVICE_REQUEST;
    ULONG_PTR info = 0;

    UNREFERENCED_PARAMETER(Queue);
    UNREFERENCED_PARAMETER(OutputBufferLength);
    UNREFERENCED_PARAMETER(InputBufferLength);

    switch (IoControlCode) {
    case IOCTL_MMF_GET_INFO: {
        PMMF_INFO out;
        status = WdfRequestRetrieveOutputBuffer(Request, sizeof(MMF_INFO), (PVOID *)&out, NULL);
        if (NT_SUCCESS(status)) {
            RtlZeroMemory(out, sizeof(*out));
            out->Version = MMF_VERSION;
            WdfSpinLockAcquire(g.Lock);
            if (g.ActiveFilter != NULL) {
                PFILTER_CONTEXT ctx = FilterGetContext(g.ActiveFilter);
                out->Channels = (ctx->ControlChannel != NULL ? MMF_CHANNEL_CONTROL : 0) |
                                (ctx->InterruptChannel != NULL ? MMF_CHANNEL_INTERRUPT : 0);
            }
            out->Generation = g.Generation;
            out->Flags = g.Flags;
            out->ReportsSeen = g.ReportsSeen;
            out->Dropped = g.Dropped;
            out->InboundCapacity = g.InboundCapacity;
            out->InboundErrors = g.InboundErrors;
            out->LastInboundStatus = g.LastInboundStatus;
            out->Rewritten = g.Rewritten;
            out->StdReportLen = g.StdReportLen != 0 ? g.StdReportLen : MM1_STD_REPORT_LEN_DEFAULT;
            out->Mm2ReportLen = g.Mm2ReportLen;
            WdfSpinLockRelease(g.Lock);
            info = sizeof(MMF_INFO);
        }
        break;
    }
    case IOCTL_MMF_SET_FLAGS: {
        PULONG in;
        size_t inLen;
        status = WdfRequestRetrieveInputBuffer(Request, sizeof(ULONG), (PVOID *)&in, &inLen);
        if (NT_SUCCESS(status) && (inLen != sizeof(ULONG) || (*in & ~MMF_VALID_FLAGS) != 0)) {
            status = STATUS_INVALID_PARAMETER;
        }
        if (NT_SUCCESS(status)) {
            WdfSpinLockAcquire(g.Lock);
            g.Flags = *in;
            WdfSpinLockRelease(g.Lock);
        }
        break;
    }
    case IOCTL_MMF_SET_FEATURE: {
        PUCHAR in;
        size_t inLen;
        WDFDEVICE active;
        status = WdfRequestRetrieveInputBuffer(Request, 1, (PVOID *)&in, &inLen);
        if (!NT_SUCCESS(status)) {
            break;
        }
        if (!FeatureAllowed(in, inLen)) {
            status = STATUS_ACCESS_DENIED;
            break;
        }
        WdfSpinLockAcquire(g.Lock);
        active = g.ActiveFilter;
        if (active != NULL) {
            WdfObjectReference(active);
        }
        WdfSpinLockRelease(g.Lock);
        if (active == NULL) {
            status = STATUS_DEVICE_NOT_CONNECTED;
            break;
        }
        status = FilterSendSetFeature(active, in, inLen);
        WdfObjectDereference(active);
        break;
    }
    default:
        break;
    }

    WdfRequestCompleteWithInformation(Request, status, info);
}

VOID
ControlEvtFileCleanup(_In_ WDFFILEOBJECT FileObject)
{
    WDFQUEUE readQueue;
    WDFREQUEST request;

    /* App closed or crashed: give the buttons back to Windows. */
    WdfSpinLockAcquire(g.Lock);
    g.Flags = MMF_DEFAULT_FLAGS;
    g.Count = 0;
    readQueue = g.ReadQueue;
    WdfSpinLockRelease(g.Lock);

    /* Don't leave this handle's reads parked in the queue. Called at
     * PASSIVE_LEVEL while the control device (and its queue) still exists. */
    if (readQueue != NULL) {
        while (NT_SUCCESS(WdfIoQueueRetrieveRequestByFileObject(readQueue, FileObject, &request))) {
            WdfRequestComplete(request, STATUS_CANCELLED);
        }
    }
}
