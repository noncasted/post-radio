// ES5 only. Owns the playback queue, watchdog and per-track diagnostics.
window.radioPlayer = window.radioPlayer || {};

(function (player, core, presence, screenWakeLock) {
    var DEFAULTS = {
        volume: 0.5,
        startupTimeoutMs: 20000,
        progressTimeoutMs: 15000,
        watchdogIntervalMs: 500,
        failuresBeforeBackoff: 3,
        reconnectDelayMs: 5000,
        preloadLeadMs: 20000,
        starvedRetryMs: 3000,
        maxEvents: 40
    };

    var BUFFERING_EVENTS = ["waiting", "stalled"];
    var TRACKED_EVENTS = ["loadedmetadata", "loadeddata", "durationchange", "play", "pause", "seeking", "seeked", "abort", "emptied",
        "playing", "canplay", "canplaythrough", "suspend"];

    var state = {
        callbacks: null,
        config: DEFAULTS,
        audio: null,
        preload: null,
        handlers: [],
        queue: [],
        current: null,
        diag: null,
        started: false,
        paused: false,
        advancing: false,
        watchdogTimer: null,
        reconnectTimer: null,
        lastStarvedAt: 0,
        consecutiveFailures: 0,
        preloadedUrl: null
    };

    function config() {
        return state.config;
    }

    function newDiagnostics() {
        return {
            createdAt: core.now(),
            startedAt: null,
            lastMediaTime: 0,
            lastProgressAt: null,
            watchdogSince: null,
            bufferingStartedAt: null,
            bufferingCount: 0,
            bufferingTotalMs: 0,
            hiddenSince: core.isHidden() ? core.now() : null,
            hiddenMs: 0,
            playAttempt: 0,
            events: [],
            playErrorName: null,
            playErrorMessage: null,
            lastErrorCode: null,
            lastErrorMessage: null
        };
    }

    function recordEvent(name) {
        var diag = state.diag;

        if (!diag)
            return;

        diag.events.push({
            name: name,
            atSeconds: (core.now() - diag.createdAt) / 1000,
            currentTime: state.audio ? core.safeNumber(state.audio.currentTime) : null,
            readyState: state.audio ? state.audio.readyState : 0,
            networkState: state.audio ? state.audio.networkState : 0
        });

        while (diag.events.length > config().maxEvents)
            diag.events.shift();
    }

    function endBuffering(diag, now) {
        if (diag.bufferingStartedAt !== null) {
            diag.bufferingTotalMs += now - diag.bufferingStartedAt;
            diag.bufferingStartedAt = null;
        }
    }

    function markBuffering() {
        var diag = state.diag;

        if (!diag || diag.bufferingStartedAt !== null)
            return;

        diag.bufferingStartedAt = core.now();
        diag.bufferingCount++;
    }

    function buildDiagnostics() {
        var diag = state.diag || newDiagnostics();
        var audio = state.audio;
        var now = core.now();
        var bufferingMs = diag.bufferingTotalMs
            + (diag.bufferingStartedAt !== null ? now - diag.bufferingStartedAt : 0);

        return {
            currentTime: audio ? core.safeNumber(audio.currentTime) : null,
            duration: audio ? core.safeNumber(audio.duration) : null,
            bufferedEnd: core.bufferedEnd(audio),
            readyState: audio ? audio.readyState : 0,
            networkState: audio ? audio.networkState : 0,
            paused: audio ? audio.paused : true,
            ended: audio ? audio.ended : false,
            seeking: audio ? audio.seeking : false,
            errorCode: diag.lastErrorCode !== null ? diag.lastErrorCode : core.errorCode(audio),
            errorMessage: diag.lastErrorMessage !== null ? diag.lastErrorMessage : core.errorMessage(audio),
            playErrorName: diag.playErrorName,
            playErrorMessage: diag.playErrorMessage,
            bufferingCount: diag.bufferingCount,
            bufferingTotalSeconds: bufferingMs / 1000,
            sinceStartSeconds: diag.startedAt !== null ? (now - diag.startedAt) / 1000 : 0,
            sinceProgressSeconds: diag.lastProgressAt !== null ? (now - diag.lastProgressAt) / 1000 : 0,
            hidden: core.isHidden(),
            visibilityState: core.visibilityState(),
            hiddenSeconds: (diag.hiddenMs + (diag.hiddenSince !== null ? now - diag.hiddenSince : 0)) / 1000,
            events: diag.events,
            userAgent: navigator.userAgent
        };
    }

    function attach() {
        detach();

        var audio = state.audio;

        if (!audio)
            return;

        var add = function (name, handler) {
            audio.addEventListener(name, handler);
            state.handlers.push(["audio", name, handler]);
        };

        var i;

        for (i = 0; i < BUFFERING_EVENTS.length; i++) {
            add(BUFFERING_EVENTS[i], (function (name) {
                return function () {
                    recordEvent(name);
                    if (!state.paused && audio.readyState < audio.HAVE_FUTURE_DATA)
                        markBuffering();
                };
            })(BUFFERING_EVENTS[i]));
        }

        for (i = 0; i < TRACKED_EVENTS.length; i++) {
            add(TRACKED_EVENTS[i], (function (name) {
                return function () { recordEvent(name); };
            })(TRACKED_EVENTS[i]));
        }

        add("playing", function () {
            if (player.isListening())
                presence.playing(state.current.playlistId);
        });

        add("waiting", presence.pause);
        add("pause", presence.pause);
        add("seeking", presence.pause);

        add("ended", function () {
            if (audio.ended) {
                recordEvent("ended");
                finish("ended");
            }
        });

        add("error", function () {
            if (!audio.error)
                return;

            recordEvent("error");

            if (state.diag) {
                state.diag.lastErrorCode = core.errorCode(audio);
                state.diag.lastErrorMessage = core.errorMessage(audio);
            }

            var code = core.errorCode(audio);
            finish("media-error:" + (code === null ? "unknown" : code));
        });

        var visibilityHandler = function () {
            var diag = state.diag;
            if (!diag)
                return;

            if (core.isHidden()) {
                if (diag.hiddenSince === null)
                    diag.hiddenSince = core.now();
            } else if (diag.hiddenSince !== null) {
                diag.hiddenMs += core.now() - diag.hiddenSince;
                diag.hiddenSince = null;
            }
        };

        document.addEventListener("visibilitychange", visibilityHandler);
        state.handlers.push(["document", "visibilitychange", visibilityHandler]);
        screenWakeLock.attach(audio);
    }

    function detach() {
        screenWakeLock.detach();

        var i;

        for (i = 0; i < state.handlers.length; i++) {
            var entry = state.handlers[i];

            if (entry[0] === "document")
                document.removeEventListener(entry[1], entry[2]);
            else if (state.audio)
                state.audio.removeEventListener(entry[1], entry[2]);
        }

        state.handlers = [];
    }

    function applyVolume() {
        var volume = Math.min(1, Math.max(0, state.config.volume));

        if (state.audio) {
            state.audio.volume = volume;
            state.audio.muted = volume <= 0;
        }

        if (state.preload)
            state.preload.muted = true;
    }

    function stopAudio() {
        if (!state.audio)
            return;

        try {
            state.audio.pause();
            state.audio.removeAttribute("src");
            state.audio.load();
        } catch (e) {
            core.log("stop failed", e);
        }
    }

    function clearPreload() {
        state.preloadedUrl = null;

        if (!state.preload)
            return;

        try {
            state.preload.removeAttribute("src");
            state.preload.load();
        } catch (e) {
            core.log("preload clear failed", e);
        }
    }

    function maybePreloadNext() {
        if (!state.preload || state.queue.length === 0 || !state.audio)
            return;

        var next = state.queue[0];

        if (state.preloadedUrl === next.url)
            return;

        var duration = core.safeNumber(state.audio.duration);
        var currentTime = core.safeNumber(state.audio.currentTime);

        if (duration === null || currentTime === null)
            return;

        // Only start the second download near the end, so it cannot starve playback.
        if ((duration - currentTime) * 1000 > config().preloadLeadMs)
            return;

        state.preloadedUrl = next.url;

        try {
            state.preload.src = next.url;
            state.preload.load();
        } catch (e) {
            core.log("preload failed", e);
            state.preloadedUrl = null;
        }
    }

    function requestQueue(reason) {
        var now = core.now();

        if (now - state.lastStarvedAt < config().starvedRetryMs)
            return;

        state.lastStarvedAt = now;
        state.callbacks.onQueueStarved(reason);
    }

    function cancelReconnect() {
        window.clearTimeout(state.reconnectTimer);
        state.reconnectTimer = null;
    }

    function playNext() {
        if (!state.started || state.advancing || state.paused || state.reconnectTimer !== null)
            return;

        if (state.queue.length === 0) {
            state.current = null;
            stopAudio();
            requestQueue("queue-empty");
            return;
        }

        var track = state.queue.shift();
        state.current = track;
        state.callbacks.onTrackSelected(track);
        state.diag = newDiagnostics();
        clearPreload();

        var audio = state.audio;

        if (!audio) {
            finishTrack(track, "no-audio-element", buildDiagnostics());
            return;
        }

        try {
            audio.pause();
            audio.src = track.url;
            audio.load();
        } catch (e) {
            core.warn("load failed", e);
        }

        applyVolume();
        state.diag.startedAt = core.now();
        state.diag.watchdogSince = state.diag.startedAt;
        playCurrent();
    }

    function playCurrent() {
        var track = state.current;
        var diag = state.diag;
        var attempt = ++diag.playAttempt;
        var promise;

        function isActive() {
            return state.diag === diag && diag.playAttempt === attempt && !state.paused;
        }

        function onStarted() {
            if (isActive())
                state.callbacks.onTrackStarted(track);
        }

        function onRejected(error) {
            if (isActive())
                onPlayRejected(error);
        }

        try {
            promise = state.audio.play();
        } catch (e) {
            onRejected(e);
            return;
        }

        if (promise && promise.then)
            promise.then(onStarted, onRejected);
        else
            onStarted();
    }

    function onPlayRejected(error) {
        var name = (error && error.name) ? error.name : "unknown";
        state.diag.playErrorName = name;
        state.diag.playErrorMessage = (error && error.message) ? error.message : "";

        if (name === "NotAllowedError") {
            state.paused = true;
            state.callbacks.onPlayBlocked(state.current, buildDiagnostics());
            return;
        }

        core.warn("play failed", error);

        finish("play-failed:" + name);
    }

    function finish(reason) {
        var track = state.current;

        if (!track || state.advancing)
            return;

        finishTrack(track, reason, buildDiagnostics());
    }

    function finishTrack(track, reason, diagnostics) {
        presence.pause();
        state.advancing = true;
        state.current = null;
        state.diag = null;

        var normal = ["ended", "skip-requested", "previous-requested", "playlist-changed"];
        var failed = normal.indexOf(reason) === -1;
        state.consecutiveFailures = failed ? state.consecutiveFailures + 1 : 0;
        diagnostics.consecutiveFailures = state.consecutiveFailures;

        var reconnecting = state.consecutiveFailures >= config().failuresBeforeBackoff;
        if (reconnecting) {
            stopAudio();
            state.reconnectTimer = window.setTimeout(function () {
                state.reconnectTimer = null;
                playNext();
            }, config().reconnectDelayMs);
        }

        state.callbacks.onTrackFinished(track, reason, diagnostics, reconnecting);
        state.advancing = false;
        playNext();
    }

    function watchdogReason(diag, audio) {
        var now = core.now();
        var currentTime = core.safeNumber(audio.currentTime);
        var advanced = currentTime !== null && currentTime > diag.lastMediaTime;
        if (currentTime !== null)
            diag.lastMediaTime = currentTime;

        // Media readiness and timeupdate events can fire without advancing the playhead.
        if (advanced && !audio.paused && !audio.seeking) {
            diag.lastProgressAt = now;
            diag.watchdogSince = now;
            endBuffering(diag, now);
            state.consecutiveFailures = 0;
            return null;
        }

        var elapsed = now - diag.watchdogSince;
        if (diag.lastProgressAt === null)
            return elapsed >= config().startupTimeoutMs ? "startup-timeout" : null;

        if (elapsed < config().progressTimeoutMs)
            return null;

        return audio.readyState < audio.HAVE_FUTURE_DATA ? "buffering-timeout" : "progress-timeout";
    }

    function tick() {
        if (!state.started || state.paused)
            return;

        if (!state.current) {
            if (state.queue.length > 0)
                playNext();
            else
                requestQueue("idle");

            return;
        }

        maybePreloadNext();

        var reason = watchdogReason(state.diag, state.audio);

        if (reason === null)
            return;

        core.warn("watchdog trip: " + reason);
        finish(reason);
    }

    player.init = function (callbacks, options) {
        var key;

        state.callbacks = callbacks;
        state.config = {};

        for (key in DEFAULTS) {
            if (DEFAULTS.hasOwnProperty(key))
                state.config[key] = DEFAULTS[key];
        }

        if (options) {
            for (key in options) {
                if (options.hasOwnProperty(key) && options[key] !== null && options[key] !== undefined)
                    state.config[key] = options[key];
            }
        }

        state.audio = document.getElementById("audio");
        state.preload = document.getElementById("audio-preload");
        attach();
        applyVolume();

        if (state.watchdogTimer !== null)
            window.clearInterval(state.watchdogTimer);

        state.watchdogTimer = window.setInterval(tick, state.config.watchdogIntervalMs);
    };

    // The online counter asks this: a listener is a browser with a track actually running.
    player.isListening = function () {
        var audio = state.audio;

        return state.started
               && state.current !== null
               && audio !== null
               && audio.paused === false
               && audio.ended === false;
    };

    player.enqueue = function (tracks) {
        if (!tracks || !tracks.length)
            return;

        for (var i = 0; i < tracks.length; i++)
            state.queue.push(tracks[i]);

        if (state.started && !state.current)
            playNext();
    };

    player.queueLength = function () {
        return state.queue.length + (state.current ? 1 : 0);
    };

    player.start = function () {
        presence.start(player.isListening);
        state.started = true;
        state.paused = false;
        playNext();
    };

    player.skip = function () {
        cancelReconnect();
        state.paused = false;

        if (!state.current) {
            playNext();
            return;
        }

        finish("skip-requested");
    };

    player.previous = function (track) {
        cancelReconnect();
        if (state.current && state.current !== track)
            state.queue.unshift(state.current);

        state.queue.unshift(track);
        state.paused = false;
        if (state.current)
            finish("previous-requested");
        else
            playNext();
    };

    player.reset = function (reason) {
        cancelReconnect();
        state.consecutiveFailures = 0;
        state.queue = [];
        clearPreload();

        if (state.current)
            finish(reason || "playlist-changed");

        stopAudio();
        state.current = null;
        state.diag = null;
    };

    player.setPaused = function (paused) {
        state.paused = paused === true;

        if (state.paused) {
            if (state.diag)
                endBuffering(state.diag, core.now());

            if (state.audio) {
                try {
                    state.audio.pause();
                } catch (e) {
                    core.log("pause failed", e);
                }
            }

            return;
        }

        if (!state.started)
            return;

        // Nothing is loaded when the pause outlived the track it started on: take the next one.
        if (!state.current) {
            playNext();
            return;
        }

        state.diag.watchdogSince = core.now();
        state.diag.lastMediaTime = core.safeNumber(state.audio.currentTime) || 0;
        playCurrent();
    };

    player.setVolume = function (value) {
        state.config.volume = value;
        applyVolume();
    };

    player.dispose = function () {
        cancelReconnect();
        presence.stop();

        if (state.watchdogTimer !== null) {
            window.clearInterval(state.watchdogTimer);
            state.watchdogTimer = null;
        }

        detach();
        stopAudio();
        clearPreload();
        state.callbacks = null;
        state.queue = [];
        state.current = null;
        state.diag = null;
        state.started = false;
        state.paused = false;
        state.consecutiveFailures = 0;
    };
})(window.radioPlayer, window.radioCore, window.radioPresence, window.radioScreenWakeLock);
