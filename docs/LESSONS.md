# Lessons

What went wrong in this app, so it happens once (DOC-06). Three lines each: what happened, why, what prevents it now. Read this and `base/LESSONS.md` before work. Nothing private (SEC-06).

**22 Dec 2026, the night lift said "check could not run".** The workflow `build` had no `workflow_dispatch` trigger, so `base/tools/check-gh.sh` (and the lift, which uses it) could not start it; only a pull request ran it. Now `build.yml` has `workflow_dispatch`; a new app's workflow needs it from the start (base told).
