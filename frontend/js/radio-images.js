// ES5 slideshow with image preloading and cross-fades.
window.radioImages = window.radioImages || {};

(function (images) {
    var gallery = document.getElementById("picture-link");
    var domain = window.location.hostname.replace(/^www\./, "");
    var galleryRoot = domain === "post-radio.ru" || domain === "post-radio.com"
        ? "https://pictures." + domain + "/" : "/pictures/";
    var REFILL_THRESHOLD = 3;

    var state = {
        requestMore: null,
        pictures: [],
        index: 0,
        intervalMs: 8000,
        fadeMs: 1000,
        timer: null,
        active: "b",
        pendingRefill: false,
        loading: false,
        slots: null
    };

    function findSlots() {
        var slot = function (name) {
            var element = document.getElementById("image-" + name);
            return {
                element: element,
                layers: element.getElementsByTagName("img"),
                main: element.querySelector(".station-slide-main"),
                hideTimer: null
            };
        };

        return { a: slot("a"), b: slot("b") };
    }

    function setSlot(slot, url, visible) {
        window.clearTimeout(slot.hideTimer);
        slot.hideTimer = null;

        if (url !== null) {
            for (var i = 0; i < slot.layers.length; i++)
                slot.layers[i].src = url;
        }

        slot.element.style.transition = "opacity " + state.fadeMs + "ms ease-in-out";
        slot.element.style.opacity = visible ? "1" : "0";
        slot.main.style.pointerEvents = visible ? "auto" : "none";

        if (visible) {
            slot.element.style.visibility = "visible";
            return;
        }

        slot.hideTimer = window.setTimeout(function () {
            slot.hideTimer = null;
            slot.element.style.visibility = "hidden";
        }, state.fadeMs + 50);
    }

    function preload(url, done) {
        if (!url) {
            done(false);
            return;
        }

        var image = new Image();
        var settled = false;
        var settle = function (ok) {
            if (settled)
                return;

            settled = true;
            done(ok);
        };

        image.onload = function () { settle(true); };
        image.onerror = function () { settle(false); };
        image.src = url;

        // A TV that never fires onload must not freeze the slideshow.
        window.setTimeout(function () { settle(false); }, 15000);
    }

    function nextPicture() {
        if (state.index === state.pictures.length)
            return null;

        var picture = state.pictures[state.index];
        state.index++;

        if (state.pictures.length - state.index <= REFILL_THRESHOLD && !state.pendingRefill) {
            state.pendingRefill = true;
            state.requestMore();
        }

        return picture;
    }

    function step() {
        var slots = state.slots;
        if (!slots || state.loading)
            return;

        var picture = nextPicture();

        if (picture === null)
            return;

        state.loading = true;
        preload(picture.url, function (ok) {
            if (state.slots !== slots)
                return;

            state.loading = false;
            if (!ok)
                return;

            var incoming = state.active === "a" ? slots.b : slots.a;
            var outgoing = state.active === "a" ? slots.a : slots.b;

            setSlot(incoming, picture.url, true);
            if (domain !== "hide.post-radio.ru" && domain !== "hide.post-radio.com") {
                gallery.href = galleryRoot + "#" + picture.id;
                gallery.hidden = false;
            }
            setSlot(outgoing, null, false);
            state.active = state.active === "a" ? "b" : "a";
        });
    }

    function restartTimer() {
        if (state.timer !== null)
            window.clearInterval(state.timer);

        state.timer = window.setInterval(step, state.intervalMs);
    }

    images.setTiming = function (intervalMs, fadeMs) {
        if (fadeMs || fadeMs === 0)
            state.fadeMs = fadeMs;

        if (intervalMs && state.intervalMs !== intervalMs) {
            state.intervalMs = intervalMs;

            if (state.timer !== null)
                restartTimer();
        }
    };

    images.start = function (requestMore, pictures) {
        state.requestMore = requestMore;
        state.slots = findSlots();
        state.pictures = pictures || [];
        state.index = 0;
        state.pendingRefill = false;
        state.loading = false;
        state.active = "b";
        setSlot(state.slots.a, null, false);
        setSlot(state.slots.b, null, false);

        step();
        restartTimer();
    };

    images.append = function (pictures) {
        state.pendingRefill = false;

        if (!state.slots || !pictures || !pictures.length)
            return;

        state.pictures = state.pictures.slice(state.index).concat(pictures);
        state.index = 0;
    };

    images.dispose = function () {
        if (state.timer !== null) {
            window.clearInterval(state.timer);
            state.timer = null;
        }

        if (state.slots) {
            var slots = [state.slots.a, state.slots.b];

            for (var i = 0; i < slots.length; i++) {
                if (slots[i].hideTimer !== null) {
                    window.clearTimeout(slots[i].hideTimer);
                    slots[i].hideTimer = null;
                }
            }
        }

        state.requestMore = null;
        state.pictures = [];
        state.index = 0;
        state.slots = null;
    };
})(window.radioImages);
