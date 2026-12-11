// Coordinates the browser's playback queue with the existing radio API.
window.mountRadioPlayback = function (player, api, onChange, notify) {
    var queueTarget = 3;
    var maxStreamLookups = 12;
    var maxHistory = 40;
    var allPlaylistId = "00000000-0000-0000-0000-000000000000";
    var sessionId = Date.now().toString(36) + "-" + Math.random().toString(36).slice(2);
    var playlistId = "";
    var generation = 0;
    var request;
    var retryTimer;
    var songs = null;
    var songIndex = 0;
    var streamLookups = 0;
    var history = [];
    var current = null;
    var started = false;
    var playing = false;
    var retryMessage = "";

    function render() {
        var currentInHistory = history.length > 0 && history[history.length - 1] === current;
        onChange({
            current: current,
            playing: playing,
            canPrevious: history.length > (currentInHistory ? 1 : 0),
            canNext: started && player.queueLength() > (current ? 1 : 0)
        });
    }

    function shuffle(items) {
        for (var index = items.length - 1; index > 0; index--) {
            var other = Math.floor(Math.random() * (index + 1));
            var item = items[index];
            items[index] = items[other];
            items[other] = item;
        }
    }

    function cancelRetry() {
        window.clearTimeout(retryTimer);
        retryTimer = null;
        retryMessage = "";
    }

    function report(reason, track, diagnostics, candidate, statusCode) {
        var normal = ["ended", "skip-requested", "previous-requested", "playlist-changed", "missing-stream"];
        var severity = normal.indexOf(reason) >= 0 ? "info" : "warning";
        var titles = {
            ended: "Трек доигран",
            "skip-requested": "Пропущено пользователем",
            "previous-requested": "Переход к предыдущему треку",
            "playlist-changed": "Смена плейлиста",
            "missing-stream": "Трек недоступен",
            "stream-url-failed": "Не удалось получить URL трека",
            "play-blocked": "Браузер заблокировал автозапуск",
            "startup-timeout": "Трек не стартовал",
            "progress-timeout": "Воспроизведение остановилось",
            "buffering-timeout": "Буферизация заняла слишком много времени"
        };

        api.report({
            sessionId: sessionId,
            timestampUtc: new Date().toISOString(),
            reason: reason,
            severity: severity,
            title: titles[reason] || "Ошибка воспроизведения",
            songId: track ? track.songId : null,
            songLabel: track ? track.author + " — " + track.name : null,
            candidateSongId: candidate ? candidate.id : null,
            candidateSongLabel: candidate ? candidate.author + " — " + candidate.name : null,
            streamStatusCode: statusCode || null,
            streamIsNotFound: statusCode === 404,
            audioState: diagnostics || null
        });
    }

    function retry(message, reloadSongs) {
        cancelRetry();
        retryMessage = message;
        if (playing)
            notify(message);

        retryTimer = window.setTimeout(function () {
            retryTimer = null;
            retryMessage = "";
            streamLookups = 0;
            if (reloadSongs)
                songs = null;
            fillQueue();
        }, 5000);
    }

    function fillQueue() {
        if (request || retryTimer || player.queueLength() >= queueTarget)
            return;

        var version = generation;
        if (songs === null) {
            var query = playlistId ? "?playlistId=" + encodeURIComponent(playlistId) : "";
            request = api.getJson("songs" + query, function (items) {
                if (version !== generation)
                    return;

                request = null;
                if (!items) {
                    retry("Сервер радио недоступен. Повторим через 5 секунд.", true);
                    return;
                }

                songs = items;
                songIndex = 0;
                shuffle(songs);
                fillQueue();
            });
            return;
        }

        if (!songs.length) {
            retry("В плейлисте пока нет доступных треков.", true);
            return;
        }

        if (streamLookups >= Math.min(maxStreamLookups, songs.length)) {
            retry("Аудиопотоки недоступны. Повторим через 5 секунд.", true);
            return;
        }

        var song = songs[songIndex];
        songIndex = (songIndex + 1) % songs.length;
        streamLookups++;
        request = api.stream(song.id, function (code, body) {
            if (version !== generation)
                return;

            request = null;
            var url = body.trim();
            if (code === 200 && url) {
                streamLookups = 0;

                player.enqueue([{
                    songId: song.id,
                    url: url,
                    author: song.author,
                    name: song.name,
                    playlistId: playlistId || allPlaylistId
                }]);
                render();
            } else {
                report(code === 404 ? "missing-stream" : "stream-url-failed", current, null, song, code);
                if (code !== 404) {
                    retry("Сервер аудио недоступен. Повторим через 5 секунд.", false);
                    return;
                }
            }

            fillQueue();
        });
    }

    function choosePlaylist(id) {
        generation++;
        cancelRetry();
        if (request)
            request.abort();

        request = null;
        playlistId = id;
        songs = null;
        streamLookups = 0;
        history = [];
        current = null;
        player.reset("playlist-changed");
        render();
        fillQueue();
    }

    player.init({
        onQueueStarved: fillQueue,
        onTrackSelected: function (track) {
            current = track;
            render();
        },
        onTrackStarted: function (track) {
            if (history[history.length - 1] !== track)
                history.push(track);
            if (history.length > maxHistory)
                history.shift();

            render();
        },
        onTrackFinished: function (track, reason, diagnostics, reconnecting) {
            if (reason === "playlist-changed")
                return;

            current = null;
            report(reason, track, diagnostics);
            if (playing && reconnecting)
                notify("Несколько треков подряд не удалось воспроизвести. Повторим через 5 секунд.");
            else if (playing && /^(startup|progress|buffering)-timeout$/.test(reason))
                notify("Звук прервался. Переключаем трек.");
            else if (playing && /^(media-error|play-failed):/.test(reason))
                notify("Не удалось воспроизвести трек.");

            render();
            fillQueue();
        },
        onPlayBlocked: function (track, diagnostics) {
            playing = false;
            report("play-blocked", track, diagnostics);
            notify("Нажмите Play на нижней панели, чтобы запустить звук.");
            render();
        }
    });

    return {
        choosePlaylist: choosePlaylist,
        toggle: function () {
            playing = !playing;
            if (playing && retryMessage)
                notify(retryMessage);

            if (!started) {
                started = true;
                player.start();
                fillQueue();
            } else {
                player.setPaused(!playing);
            }

            render();
        },
        previous: function () {
            if (history[history.length - 1] === current)
                history.pop();
            var track = history[history.length - 1];
            if (!track)
                return;

            playing = true;
            player.previous(track);
            render();
        },
        next: function () {
            playing = true;
            player.skip();
            render();
        }
    };
};
