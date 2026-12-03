'use strict';

(() => {
  const root = document.documentElement;
  const toggle = document.getElementById('theme');
  const themeColor = document.querySelector('meta[name="theme-color"]');
  const systemTheme = matchMedia('(prefers-color-scheme: dark)');
  const key = 'dicode-theme';
  let preference;
  try { preference = localStorage.getItem(key); } catch { /* Optional storage. */ }
  if (preference !== 'light' && preference !== 'dark') preference = null;
  const render = () => {
    const theme = preference || (systemTheme.matches ? 'dark' : 'light');
    root.dataset.theme = theme;
    toggle?.setAttribute('aria-pressed', String(theme === 'dark'));
    themeColor?.setAttribute('content', theme === 'dark' ? '#171a20' : '#edf0f3');
  };
  render();
  systemTheme.addEventListener('change', render);
  toggle?.addEventListener('click', () => {
    preference = root.dataset.theme === 'dark' ? 'light' : 'dark';
    try { localStorage.setItem(key, preference); } catch { /* This visit still updates. */ }
    render();
  });
})();
