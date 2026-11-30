// Bitwarden closes its pop-out (after you unlock, say) with the extension API.
document.getElementById("c").onclick = () => window.close();
document.getElementById("w").onclick = async () =>
  chrome.windows.remove((await chrome.windows.getCurrent()).id);
document.getElementById("t").onclick = async () =>
  chrome.tabs.remove((await chrome.tabs.getCurrent()).id);
