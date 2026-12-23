// Runs before the page is drawn (not deferred), so a chosen Light or Dark theme doesn't flash.
// "Auto" (the default) needs nothing: the stylesheet follows the device setting.
(function () {
  try {
    var theme = localStorage.getItem('gh.theme');
    if (theme === 'light' || theme === 'dark') document.documentElement.dataset.theme = theme;
  } catch (e) { /* storage blocked: stay on Auto */ }
})();
