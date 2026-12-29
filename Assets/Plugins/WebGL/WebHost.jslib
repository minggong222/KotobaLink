// Calls from the game to the page that hosts it (see WebGLTemplates/OneStore/index.html).
mergeInto(LibraryManager.library, {
  KotobaWebQuit: function () {
    if (window.kotobaHost && window.kotobaHost.quit) window.kotobaHost.quit();
  },
  KotobaWebReady: function () {
    if (window.kotobaHost && window.kotobaHost.ready) window.kotobaHost.ready();
  },
  KotobaWebCount: function (name) {
    if (window.kotobaHost && window.kotobaHost.count) window.kotobaHost.count(UTF8ToString(name));
  }
});
