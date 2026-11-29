// Ctrl+Shift+P: float the page's video in a window above everything (Chromium's
// picture-in-picture), or bring it back. Run with a user gesture, as PiP requires.
(async () => {
  if (document.pictureInPictureElement) { await document.exitPictureInPicture(); return 'closed'; }
  const area = v => { const r = v.getBoundingClientRect(); return r.width * r.height; };
  const videos = [...document.querySelectorAll('video')]
    .filter(v => v.readyState > 0 && !v.disablePictureInPicture && area(v) > 0);
  if (!videos.length) return 'none';
  // The one playing wins; among those, the biggest.
  videos.sort((a, b) => (Number(!b.paused) - Number(!a.paused)) || (area(b) - area(a)));
  try { await videos[0].requestPictureInPicture(); return 'open'; }
  catch (e) { return 'failed: ' + e.message; }
})();
