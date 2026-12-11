(function () {
    var station = document.querySelector(".station");
    var message = station.querySelector("[data-chat-message]");
    var playlistPicker = station.querySelector("#playlist-picker");
    var nameDialog = station.querySelector("[data-chat-popup]");
    var hideDelayMs = 2000;
    var timer;
    var keyboardNavigation = false;
    var pointerHeld = false;

    function restartTimer() {
        window.clearTimeout(timer);
        timer = window.setTimeout(function () {
            var focused = document.activeElement;
            if (pointerHeld || focused === message || focused === playlistPicker || !nameDialog.hidden ||
                (keyboardNavigation && station.contains(focused)))
                return;

            station.classList.add("is-idle");
        }, hideDelayMs);
    }

    function show() {
        station.classList.remove("is-idle");
        restartTimer();
    }

    function startPointer() {
        pointerHeld = true;
        keyboardNavigation = false;
        show();
    }

    function releasePointer() {
        pointerHeld = false;
        restartTimer();
    }

    window.addEventListener("mousemove", show);
    window.addEventListener("mousedown", startPointer);
    window.addEventListener("mouseup", releasePointer);
    window.addEventListener("touchstart", startPointer);
    window.addEventListener("touchend", releasePointer);
    window.addEventListener("touchcancel", releasePointer);
    window.addEventListener("blur", releasePointer);
    window.addEventListener("keydown", function (event) {
        if (event.key === "Tab" || event.keyCode === 9)
            keyboardNavigation = true;

        show();
    }, true);
    station.addEventListener("focusin", show);
    station.addEventListener("focusout", restartTimer);
    show();
})();
