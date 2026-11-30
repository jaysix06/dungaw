// Opens its popup page in a pop-up window, as Bitwarden does for passkeys
// (Dungaw shows it in its panel), and an ordinary page as a tab (stays a tab).
// The tab's address carries what chrome.windows.create gave back: Bitwarden
// needs the window's id (a passkey request is dropped without it).
chrome.runtime.onInstalled.addListener(async () => {
  const w = await chrome.windows.create({ url: "win.html?uilocation=popout", type: "popup", width: 380, height: 480 });
  const got = w ? { id: w.id, type: w.type, tabs: (w.tabs || []).map(t => t.id) } : "nothing";
  await chrome.tabs.create({ url: "page.html#created=" + encodeURIComponent(JSON.stringify(got)) });
});
