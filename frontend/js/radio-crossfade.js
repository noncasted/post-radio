// ES5 для старых браузеров телевизоров.
window.createRadioCrossfade = function (state, core) {
    var prepared = null;
    var attempt = 0;
    var pending = false;
    var failed = false;
    var fadeLength = 0;
    var timer = null;

    function remaining() {
        return state.audio.duration - state.audio.currentTime;
    }

    function applyVolume() {
        var volume = Math.min(1, Math.max(0, state.config.volume));
        var left = fadeLength ? remaining() : 0;
        var progress = fadeLength && isFinite(left) ? Math.min(1, Math.max(0, 1 - left / fadeLength)) : 0;
        var angle = progress * Math.PI / 2;

        if (state.audio) {
            state.audio.volume = volume * Math.cos(angle);
            state.audio.muted = volume <= 0;
        }

        if (state.preload) {
            state.preload.volume = volume * Math.sin(angle);
            state.preload.muted = volume <= 0 || !fadeLength;
        }
    }

    function pause() {
        window.clearTimeout(timer);
        timer = null;
        attempt++;
        pending = false;
        if (prepared)
            state.preload.pause();
    }

    function fail(error) {
        core.log("crossfade unavailable", error);
        pause();
        failed = true;
        fadeLength = 0;
        applyVolume();
    }

    function onPlaying() {
        if (state.paused || !pending)
            return;

        pending = false;
        if (!fadeLength)
            fadeLength = Math.max(0, remaining());
        applyVolume();
    }

    function onWaiting() {
        if (fadeLength) {
            fadeLength = 0;
            pending = true;
            applyVolume();
        }
    }

    function start() {
        var id = ++attempt;
        pending = true;
        try {
            var promise = state.preload.play();
            if (promise && promise.then) {
                promise.then(null, function (error) {
                    if (id === attempt)
                        fail(error);
                });
            }
        } catch (error) {
            fail(error);
        }
    }

    function update() {
        if (state.paused || !state.current || !state.preload || !state.queue.length || failed)
            return;

        var left = remaining();
        if (!isFinite(left) || left <= 0 || left * 1000 > state.config.preloadLeadMs)
            return;

        var next = state.preload;
        if (!prepared) {
            prepared = state.queue[0];
            next.addEventListener("playing", onPlaying);
            next.addEventListener("waiting", onWaiting);
            next.addEventListener("ended", fail);
            next.addEventListener("error", fail);
            try {
                next.preload = "auto";
                next.src = prepared.url;
                next.load();
            } catch (error) {
                fail(error);
                return;
            }
        }

        var delay = left * 1000 - state.config.crossfadeMs;
        if (delay <= 0) {
            // На устройствах с фиксированной громкостью оставляем обычную смену трека.
            if (!fadeLength && next.volume !== 0)
                return;

            if (!pending && next.paused && !next.ended && next.readyState >= next.HAVE_FUTURE_DATA)
                start();
            if (fadeLength)
                applyVolume();
        }

        if (timer === null && !failed) {
            timer = window.setTimeout(function () {
                timer = null;
                update();
            }, Math.max(20, delay));
        }
    }

    function clear() {
        window.clearTimeout(timer);
        timer = null;
        attempt++;
        pending = false;
        failed = false;
        fadeLength = 0;
        if (prepared) {
            state.preload.removeEventListener("playing", onPlaying);
            state.preload.removeEventListener("waiting", onWaiting);
            state.preload.removeEventListener("ended", fail);
            state.preload.removeEventListener("error", fail);
            prepared = null;
        }
    }

    function canContinue() {
        return fadeLength > 0 && prepared === state.queue[0] && !state.preload.error && !state.preload.ended;
    }

    return { update: update, applyVolume: applyVolume, pause: pause, clear: clear, canContinue: canContinue };
};
