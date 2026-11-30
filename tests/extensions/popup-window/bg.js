// Opens its popup page in a pop-up window, as Bitwarden does for passkeys
// (Dungaw shows it in its panel), and an ordinary page as a tab (stays a tab).
chrome.runtime.onInstalled.addListener(async () => {
  await chrome.windows.create({ url: "win.html?uilocation=popout", type: "popup", width: 380, height: 480 });
  await chrome.tabs.create({ url: "page.html" });
});
