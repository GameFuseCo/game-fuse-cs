// WebGL builds: writes Application.persistentDataPath to the browser's IndexedDB so the copies
// GameFuseFiles.Download keeps (saveToDevice) are still there after the page is reloaded.
// One write runs at a time; a call during a write makes one more write when it ends.
var GameFuseFilesWebGL = {
  $GameFuseFilesState: { busy: false, again: false },
  GameFuseFiles_Sync__deps: ['$GameFuseFilesState'],
  GameFuseFiles_Sync: function () {
    var state = GameFuseFilesState;
    if (state.busy) { state.again = true; return; }
    var run = function () {
      state.busy = true;
      state.again = false;
      try {
        FS.syncfs(false, function (err) {
          state.busy = false;
          if (err) console.warn('GameFuse: could not keep game files in this browser: ' + err);
          if (state.again) run();
        });
      } catch (e) {
        state.busy = false;
      }
    };
    run();
  }
};
autoAddDeps(GameFuseFilesWebGL, '$GameFuseFilesState');
mergeInto(LibraryManager.library, GameFuseFilesWebGL);
