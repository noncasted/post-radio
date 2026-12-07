// ES5 only, including for TVs that do not support Screen Wake Lock.
window.radioScreenWakeLock = window.radioScreenWakeLock || {};

(function (screenWakeLock, core) {
    var STORAGE_KEY = "radio.screenWakeLock";
    var STOP_EVENTS = ["pause", "ended", "error", "emptied"];
    var cleanup = null;

    function readPreference() {
        try {
            return window.localStorage.getItem(STORAGE_KEY) === "true";
        } catch (error) {
            core.log("screen wake lock preference unavailable", error);
            return false;
        }
    }

    function release(lock) {
        if (!lock.released) {
            lock.release().catch(function (error) {
                core.warn("screen wake lock release failed", error);
            });
        }
    }

    screenWakeLock.attach = function (audio) {
        var checkbox = document.getElementById("screen-wake-lock");
        var wakeLock = navigator.wakeLock;

        if (!checkbox || !wakeLock || typeof wakeLock.request !== "function")
            return;

        var playing = !audio.paused && !audio.ended && audio.readyState >= audio.HAVE_FUTURE_DATA;
        var wanted = false;
        var revision = 0;
        var pending = false;
        var lock = null;

        function setWanted(value) {
            if (wanted !== value) {
                wanted = value;
                revision++;
            }

            if (!wanted) {
                if (lock) {
                    release(lock);
                    lock = null;
                }

                return;
            }

            if (pending || (lock && !lock.released))
                return;

            var requestedAt = revision;
            pending = true;
            wakeLock.request("screen").then(function (grantedLock) {
                pending = false;

                if (wanted && !grantedLock.released) {
                    lock = grantedLock;
                    return;
                }

                release(grantedLock);

                if (revision !== requestedAt)
                    setWanted(wanted);
            }, function (error) {
                pending = false;
                core.log("screen wake lock request rejected", error);

                if (revision !== requestedAt)
                    setWanted(wanted);
            });
        }

        function sync() {
            setWanted(checkbox.checked && playing && !audio.paused && !audio.ended
                      && document.visibilityState === "visible");
        }

        function onPlaying() {
            playing = true;
            sync();
        }

        function onStop() {
            playing = false;
            setWanted(false);
        }

        function onPreferenceChanged() {
            try {
                window.localStorage.setItem(STORAGE_KEY, checkbox.checked ? "true" : "false");
            } catch (error) {
                core.log("screen wake lock preference could not be saved", error);
            }

            sync();
        }

        checkbox.checked = readPreference();
        checkbox.parentNode.hidden = false;
        checkbox.addEventListener("change", onPreferenceChanged);
        audio.addEventListener("playing", onPlaying);
        STOP_EVENTS.forEach(function (name) { audio.addEventListener(name, onStop); });
        document.addEventListener("visibilitychange", sync);
        sync();

        cleanup = function () {
            setWanted(false);
            checkbox.parentNode.hidden = true;
            checkbox.removeEventListener("change", onPreferenceChanged);
            audio.removeEventListener("playing", onPlaying);
            STOP_EVENTS.forEach(function (name) { audio.removeEventListener(name, onStop); });
            document.removeEventListener("visibilitychange", sync);
        };
    };

    screenWakeLock.detach = function () {
        if (cleanup) {
            cleanup();
            cleanup = null;
        }
    };
})(window.radioScreenWakeLock, window.radioCore);
