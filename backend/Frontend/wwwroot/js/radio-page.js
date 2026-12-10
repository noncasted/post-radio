(function (api, player, images) {
    var playlists = document.getElementById("playlists");
    var playlistPicker = document.getElementById("playlist-picker");
    var playlistButtons = Object.create(null);
    for (var index = 0; index < playlists.children.length; index++) {
        var renderedButton = playlists.children[index];
        playlistButtons[renderedButton.value] = renderedButton;
    }
    var trackInfo = document.getElementById("track-info");
    var name = document.getElementById("track-name");
    var artist = document.getElementById("track-artist");
    var notice = document.getElementById("radio-notice");
    var noticeTimer;
    var start = document.getElementById("start-radio");
    var transport = document.getElementById("transport");
    var play = document.getElementById("play");
    var playShape = document.getElementById("play-shape");
    var previous = document.getElementById("previous");
    var next = document.getElementById("next");
    var volume = document.getElementById("volume");
    var maxVolume = 1;
    var volumeAdjusted = false;
    var imageCursor = Math.floor(Math.random() * 16777216);
    var batchSize = 12;

    function notify(message) {
        window.clearTimeout(noticeTimer);
        notice.textContent = message;
        noticeTimer = window.setTimeout(function () { notice.textContent = ""; }, 2400);
    }

    var playback = window.mountRadioPlayback(player, api, function (state) {
        var title = state.current ? state.current.name : "";
        var author = state.current ? state.current.author : "";
        if (name.textContent !== title)
            name.textContent = title;
        if (artist.textContent !== author)
            artist.textContent = author;

        play.setAttribute("aria-label", state.playing ? "Пауза" : "Воспроизвести");
        playShape.setAttribute("d", state.playing ? "M6 4h4v16H6zM14 4h4v16h-4z" : "M8 5v14l12-7z");
        previous.disabled = !state.canPrevious;
        next.disabled = !state.canNext;
    }, notify);

    function applyVolume() {
        player.setVolume(Number(volume.value) / 100 * maxVolume);
    }

    function fetchImages(callback) {
        api.getJson("images/batch?start=" + imageCursor + "&count=" + batchSize, function (batch) {
            if (batch && batch.urls.length) {
                imageCursor = (imageCursor + batch.urls.length) % 16777216;
                callback(batch.urls);
                return;
            }

            window.setTimeout(function () { fetchImages(callback); }, 20000);
        });
    }

    function refillImages() {
        fetchImages(images.append);
    }

    previous.onclick = playback.previous;
    next.onclick = playback.next;
    volume.oninput = function () {
        volumeAdjusted = true;
        applyVolume();
    };
    volume.onchange = volume.oninput;

    var selectedPlaylist = null;

    function selectPlaylist(id) {
        if (selectedPlaylist === id)
            return;

        var pressed = playlists.querySelector('[aria-pressed="true"]');
        if (pressed)
            pressed.setAttribute("aria-pressed", "false");
        selectedPlaylist = id;
        playlistButtons[id].setAttribute("aria-pressed", "true");
        playlistPicker.value = id;
        playback.choosePlaylist(id);
    }

    playlists.onclick = function (event) {
        if (event.target.tagName === "BUTTON")
            selectPlaylist(event.target.value);
    };
    playlistPicker.onchange = function () { selectPlaylist(playlistPicker.value); };

    start.onclick = function () {
        var restoreFocus = document.activeElement === start;
        start.hidden = true;
        trackInfo.hidden = false;
        transport.hidden = false;
        if (restoreFocus)
            play.focus();

        if (selectedPlaylist === null)
            selectPlaylist("");
        playback.toggle();
    };

    play.onclick = playback.toggle;

    if (playlists.getAttribute("data-catalog-ready") === "true") {
        selectPlaylist(playlistPicker.value);
    } else {
        api.getJson("playlists", function (items) {
            var defaultId = "";
            (items || []).forEach(function (item) {
                var button = document.createElement("button");
                button.type = "button";
                button.value = item.id;
                button.textContent = item.name;
                button.setAttribute("aria-pressed", "false");
                playlists.appendChild(button);
                playlistButtons[item.id] = button;

                var option = document.createElement("option");
                option.value = item.id;
                option.textContent = item.name;
                playlistPicker.appendChild(option);

                if (!defaultId && item.isDefault)
                    defaultId = item.id;
            });

            if (selectedPlaylist === null)
                selectPlaylist(defaultId);
        });
    }

    api.getJson("options", function (options) {
        if (options) {
            maxVolume = options.maxVolume;
            if (!volumeAdjusted)
                volume.value = Math.round(options.baseVolume * 100);
            applyVolume();
        }

        fetchImages(function (urls) {
            images.start(refillImages, urls, options && {
                intervalMs: options.imageSwitchIntervalMs,
                fadeMs: options.imageFadeMs
            });
        });
    });

    window.radioChat.mount(document.querySelector(".radio-chat"), notify);
})(window.radioApi, window.radioPlayer, window.radioImages);
