// ES5 only. Presence heartbeat: the single source of the online counter.
//
// A beat is sent only while audio is really playing, so a page view, a crawler or an
// abandoned tab never counts as a listener. The client id is a coarse device fingerprint
// rather than a per-circuit id, so two tabs of the same browser collapse into one listener.
window.radioPresence = window.radioPresence || {};

(function (presence, core) {
    var ENDPOINT = "/api/radio/presence/beat";
    var STORAGE_KEY = "radio.cid";
    var BEAT_MS = 30000;
    var MAX_SAMPLE_MS = 120000;

    var clientId = null;
    var timer = null;
    var isListening = null;
    var lastBeatAt = null;
    var playbackStartedAt = null;
    var playlistId = null;

    // FNV-1a: a few lines of ES5, and collisions only cost one merged listener.
    function hash(value) {
        var result = 0x811c9dc5;

        for (var i = 0; i < value.length; i++) {
            result ^= value.charCodeAt(i);
            result = (result + (result << 1) + (result << 4) + (result << 7) + (result << 8) + (result << 24)) >>> 0;
        }

        return result.toString(16);
    }

    function fingerprint() {
        var screenPart = "0x0x0";
        var parts;

        if (window.screen)
            screenPart = window.screen.width + "x" + window.screen.height + "x" + (window.screen.colorDepth || 0);

        parts = [
            navigator.userAgent || "",
            navigator.platform || "",
            navigator.language || "",
            (navigator.languages && navigator.languages.join(",")) || "",
            navigator.hardwareConcurrency || 0,
            screenPart,
            window.devicePixelRatio || 0,
            new Date().getTimezoneOffset()
        ];

        // Two hashes over different orderings: 32 bits alone collide too eagerly.
        return hash(parts.join("|")) + hash(parts.reverse().join("|"));
    }

    function read() {
        try {
            return window.localStorage ? window.localStorage.getItem(STORAGE_KEY) : null;
        } catch (e) {
            return null;
        }
    }

    function write(value) {
        try {
            if (window.localStorage)
                window.localStorage.setItem(STORAGE_KEY, value);
        } catch (e) {
            core.log("presence: client id not persisted", e);
        }
    }

    // Storage keeps the id stable when the fingerprint drifts (a moved window, a browser
    // update); the fingerprint keeps it stable when storage is unavailable (private mode).
    presence.clientId = function () {
        if (clientId !== null)
            return clientId;

        clientId = read();

        if (!clientId) {
            clientId = fingerprint();
            write(clientId);
        }

        return clientId;
    };

    function send(headers, keepalive) {
        try {
            if (keepalive && window.fetch && window.Request && "keepalive" in window.Request.prototype) {
                window.fetch(ENDPOINT, { method: "POST", headers: headers, keepalive: true })
                    .catch(function (e) { core.log("playback sample failed", e); });
                return;
            }

            var request = new XMLHttpRequest();
            request.open("POST", ENDPOINT, true);

            for (var key in headers) {
                if (headers.hasOwnProperty(key))
                    request.setRequestHeader(key, headers[key]);
            }

            request.send();
        } catch (e) {
            core.log("presence beat failed", e);
        }
    }

    function report(isBeat, keepalive) {
        var now = core.now();
        var headers = { "X-Radio-Client-Id": presence.clientId() };

        if (playbackStartedAt !== null) {
            var elapsed = Math.min(MAX_SAMPLE_MS, Math.floor(now - playbackStartedAt));

            if (elapsed > 0) {
                headers["X-Radio-Playlist-Id"] = playlistId;
                headers["X-Radio-Played-Ms"] = String(elapsed);
                headers["X-Radio-Playback-End-Ms"] = String(new Date().getTime());
                playbackStartedAt = now;
            }
        }

        if (!isBeat) {
            if (!headers["X-Radio-Played-Ms"])
                return;

            headers["X-Radio-Playback-Only"] = "1";
        }

        send(headers, keepalive);
    }

    function tick() {
        if (isListening === null || isListening() !== true)
            return;

        var now = core.now();

        if (lastBeatAt !== null && now - lastBeatAt < BEAT_MS - 1000)
            return;

        lastBeatAt = now;
        report(true, false);
    }

    presence.playing = function (id) {
        if (id && playbackStartedAt === null) {
            playlistId = id;
            playbackStartedAt = core.now();
        }

        tick();
    };

    presence.pause = function () {
        if (playbackStartedAt === null)
            return;

        report(false, false);
        playbackStartedAt = null;
        playlistId = null;
    };

    function onPageHide() {
        if (playbackStartedAt !== null)
            report(false, true);
    }

    // Started once per page, with a predicate telling whether audio is currently playing.
    presence.start = function (listeningPredicate) {
        isListening = listeningPredicate;

        if (timer !== null)
            return;

        window.addEventListener("pagehide", onPageHide);
        timer = window.setInterval(tick, 5000);
        tick();
    };

    presence.stop = function () {
        presence.pause();
        window.removeEventListener("pagehide", onPageHide);
        lastBeatAt = null;

        if (timer !== null) {
            window.clearInterval(timer);
            timer = null;
        }

        isListening = null;
    };
})(window.radioPresence, window.radioCore);
