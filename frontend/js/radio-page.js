(function (api, player, images) {
    var playlists = document.getElementById("playlists");
    var playlistPicker = document.getElementById("playlist-picker");
    var playlistButtons = Object.create(null);
    playlistButtons[""] = playlists.querySelector("button");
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
    var chat = document.querySelector(".radio-chat");
    var maxVolume = 1;
    var volumeAdjusted = false;
    var previousCycleLastId;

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
        api.getJson("pictures", function (pictures) {
            if (!pictures || !pictures.length) {
                window.setTimeout(function () { fetchImages(callback); }, 20000);
                return;
            }

            function swap(a, b) {
                var picture = pictures[a];
                pictures[a] = pictures[b];
                pictures[b] = picture;
            }

            for (var i = pictures.length - 1; i > 0; i--)
                swap(i, Math.floor(Math.random() * (i + 1)));

            if (pictures.length > 1 && pictures[0].id === previousCycleLastId)
                swap(0, 1 + Math.floor(Math.random() * (pictures.length - 1)));

            previousCycleLastId = pictures[pictures.length - 1].id;
            callback(pictures);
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

        playback.toggle();
    };

    play.onclick = playback.toggle;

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

    fetchImages(function (pictures) {
        images.start(refillImages, pictures);
    });

    api.getJson("options", function (options) {
        if (!options)
            return;

        maxVolume = options.maxVolume;
        if (!volumeAdjusted)
            volume.value = Math.round(options.baseVolume * 100);
        applyVolume();
        images.setTiming(options.imageSwitchIntervalMs, options.imageFadeMs);
        if (typeof options.unfocusedChatImageOpacityPercent === "number")
            chat.style.setProperty("--unfocused-chat-image-opacity", options.unfocusedChatImageOpacityPercent / 100);
    });

    window.radioChat.mount(chat, notify);
})(window.radioApi, window.radioPlayer, window.radioImages);
