# Lessons

What went wrong in this app, so it happens once (DOC-06). Three lines each: what happened, why, what prevents it now. Read this and `base/LESSONS.md` before work. Nothing private (SEC-06).

**22 Dec 2026, the night lift said "check could not run".** The workflow `build` had no `workflow_dispatch` trigger, so `base/tools/check-gh.sh` (and the lift, which uses it) could not start it; only a pull request ran it. Now `build.yml` has `workflow_dispatch`; a new app's workflow needs it from the start (base told).

**22 Dec 2026, green tests and an unusable photo.** The reading was tested with a made-up reader that gives whole printed lines; the real one gives a name and its price as separate boxes, so every photo came out without names. Seen only by uploading a made-up photo to the running app. Now `ReadMapTests` holds the real boxes of that photo, straight and turned; a new reader or model gets its real output as a test first.
