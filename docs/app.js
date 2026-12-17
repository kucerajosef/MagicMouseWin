const stage = document.querySelector('.stage');
const modes = document.querySelectorAll('[data-mode]');
const captions = {
  scroll: 'Slide one finger up or down to scroll.',
  browse: 'Swipe one finger quickly to go back or forward.',
  switch: 'Swipe two fingers quickly to switch desktops.'
};
for (const button of modes) {
  button.addEventListener('click', () => {
    const mode = button.dataset.mode;
    stage.dataset.gesture = mode;
    document.querySelector('#caption').textContent = captions[mode];
    for (const option of modes) option.setAttribute('aria-pressed', String(option === button));
    for (const animation of stage.getAnimations({subtree: true})) {
      animation.currentTime = 0;
      animation.play();
    }
  });
}

// Load YouTube only when the viewer opens the tutorial. Closing it stops playback.
const tutorial = document.querySelector('.tutorial');
tutorial.addEventListener('toggle', () => {
  const template = tutorial.querySelector('template');
  if (tutorial.open) {
    template.after(template.content.cloneNode(true));
  } else {
    tutorial.querySelector('iframe')?.remove();
  }
});
// Links to #tutorial (e.g. in the header) open it as well as scrolling to it.
function openTutorialFromHash() {
  if (location.hash === '#tutorial') tutorial.open = true;
}
window.addEventListener('hashchange', openTutorialFromHash);
openTutorialFromHash();

// The GitHub "latest" endpoint excludes preview releases. Keep the static
// releases link if GitHub is unreachable or no matching installer exists.
async function updateDownload() {
  const repo = 'kucerajosef/MagicMouseWin';
  const base = 'https://github.com/' + repo + '/releases';
  const response = await fetch('https://api.github.com/repos/' + repo + '/releases?per_page=30', {
    credentials: 'omit', referrerPolicy: 'no-referrer'
  });
  if (!response.ok) return;
  const releases = await response.json();
  releases.sort((a, b) => Date.parse(b.published_at) - Date.parse(a.published_at));
  for (const release of releases) {
    const tag = release.tag_name;
    if (release.draft || !release.published_at || !/^v\d+\.\d+\.\d+$/.test(tag)) continue;
    const filename = 'MagicMouseWin-Setup-' + tag.slice(1) + '.exe';
    const url = base + '/download/' + tag + '/' + filename;
    const file = release.assets.find(asset => asset.name === filename &&
      asset.state === 'uploaded' && asset.size > 0 && asset.browser_download_url === url);
    if (!file) continue;
    const link = document.querySelector('#installer');
    link.href = url;
    link.textContent = 'Download for Windows ↓';
    document.querySelector('#version').textContent = tag + (release.prerelease ? ' preview' : '') +
      ' · x64 · ' + (file.size / 1048576).toFixed(1) + ' MB';
    document.querySelector('#release').href = base + '/tag/' + tag;
    return;
  }
}
updateDownload().catch(() => { /* The HTML fallback stays usable offline. */ });

