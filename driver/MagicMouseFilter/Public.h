/*
 * Public.h - interface shared between the MagicMouseFilter kernel driver and
 * user-mode code. The C# mirror of these definitions lives in
 * src/MagicMouse.App/DriverClient.cs; keep both in sync.
 */
#pragma once

#define MMF_DEVICE_NAME  L"\\Device\\MagicMouseFilter"
#define MMF_SYMLINK_NAME L"\\DosDevices\\MagicMouseFilter"
/* User mode opens: \\.\MagicMouseFilter */

#define MMF_VERSION 4

#define MMF_IOCTL(fn, access) CTL_CODE(FILE_DEVICE_UNKNOWN, 0x800 + (fn), METHOD_BUFFERED, access)

/* out: MMF_INFO. FILE_ANY_ACCESS so any app version can read Version. */
#define IOCTL_MMF_GET_INFO    MMF_IOCTL(0, FILE_ANY_ACCESS)
/* in: ULONG flags (MMF_FLAG_*); unknown bits are rejected. Needs a handle
 * opened for writing (the I/O manager checks it). */
#define IOCTL_MMF_SET_FLAGS   MMF_IOCTL(1, FILE_WRITE_ACCESS)
/* in: raw feature report: report id followed by data, e.g. { 0xD7, 0x01 }.
 * Sent to the mouse as a HIDP SET_REPORT(Feature) on the L2CAP control channel.
 * Only the reports the driver knows to be safe are accepted (multi-touch
 * enable for Magic Mouse 1 and 2); anything else fails with
 * STATUS_ACCESS_DENIED. Needs a handle opened for writing. */
#define IOCTL_MMF_SET_FEATURE MMF_IOCTL(2, FILE_WRITE_ACCESS)

/* Put the movement of Magic Mouse 1 multi-touch reports (0x29) into the
 * standard mouse report (0x10) Windows gets, so the cursor moves natively.
 * Without it the 0x10 report carries no movement (the app moves the cursor).
 * 0x29 is always rewritten: Windows can't take it as is. */
#define MMF_FLAG_TRANSLATE        0x00000001
/* Clear the button bits in the report given to Windows; the app then
 * generates clicks itself (needed for middle click, tap-only modes...).
 * Reset automatically when the app's handle closes. */
#define MMF_FLAG_SUPPRESS_BUTTONS 0x00000002

#define MMF_VALID_FLAGS   (MMF_FLAG_TRANSLATE | MMF_FLAG_SUPPRESS_BUTTONS)
#define MMF_DEFAULT_FLAGS MMF_FLAG_TRANSLATE

/* Largest report handed to user mode by one ReadFile. */
#define MMF_MAX_REPORT 128

#define MMF_CHANNEL_CONTROL   0x1
#define MMF_CHANNEL_INTERRUPT 0x2

typedef struct _MMF_INFO {
    ULONG Version;
    ULONG Channels;      /* MMF_CHANNEL_*: which HID L2CAP channels are known */
    ULONG Generation;    /* +1 every time the interrupt channel (re)opens */
    ULONG Flags;
    ULONG ReportsSeen;   /* reports queued for user mode since the last connect */
    ULONG Dropped;       /* reports lost because user mode did not read fast enough */
    ULONG InboundCapacity;   /* size of the receive buffer HidBth gave the last inbound transfer */
    ULONG InboundErrors;     /* inbound transfers that completed with an error */
    ULONG LastInboundStatus; /* NTSTATUS of the last failed inbound transfer */
    ULONG Rewritten;         /* 0x29 reports turned into 0x10 for Windows */
    ULONG StdReportLen;      /* length used for 0x10 reports, incl. the 0xA1 header */
} MMF_INFO, *PMMF_INFO;
