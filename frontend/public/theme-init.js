/*
 * Runs before the page is painted, so somebody who uses the dark theme never sees a white flash. It is a file and not a script in
 * the page because the Content-Security-Policy allows no inline code. The choice made with the toggle wins; without one the page
 * follows the device. ThemeService (src/app/core/ui/theme.service.ts) takes over from here and must read the same key.
 */
(function () {
  var choice = null;
  try {
    choice = localStorage.getItem('helpdesk.theme');
  } catch (error) {
    // Storage can be blocked. The device's setting still applies.
  }

  var dark = choice === 'dark' || (choice !== 'light' && matchMedia('(prefers-color-scheme: dark)').matches);
  document.documentElement.classList.toggle('dark', dark);
})();
