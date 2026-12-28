mergeInto(LibraryManager.library, {
  // The WebGL file system lives in memory until it is copied to IndexedDB. One save changes several files (temporary file, backup, replace), and a copy
  // that starts between them fails because a file it listed is gone. So the copy starts after the calling frame, and only one runs at a time.
  AIGS_SyncFiles: function () {
    var s = Module.aigsSync || (Module.aigsSync = { state: 0, again: false, tries: 0 });   // 0 idle, 1 scheduled, 2 copying
    if (s.state === 1) return;
    if (s.state === 2) { s.again = true; return; }
    var run = function () {
      s.state = 2; s.again = false;
      FS.syncfs(false, function (err) {
        s.state = 0;
        if (err && ++s.tries >= 5) { s.tries = 0; console.error("save sync failed", err); return; }
        if (!err) s.tries = 0;
        if (err || s.again) { s.state = 1; setTimeout(run, err ? 200 : 0); }
      });
    };
    s.state = 1;
    setTimeout(run, 0);
  }
});
