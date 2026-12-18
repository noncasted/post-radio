window.consoleChat = (() => {
    const states = new WeakMap();
    const threshold = 26;

    function attach(history, receiver) {
        const state = { anchor: null, edge: null, adjusting: false };
        states.set(history, state);

        history.addEventListener("scroll", () => {
            if (state.adjusting)
                return;

            const edge = history.scrollHeight <= history.clientHeight + threshold
                ? "newer"
                : history.scrollTop <= threshold
                    ? "older"
                    : history.scrollHeight - history.clientHeight - history.scrollTop <= threshold
                        ? "newer"
                        : "middle";

            if (edge === state.edge)
                return;

            state.edge = edge;
            receiver.invokeMethodAsync("HistoryScrolled", edge).catch(() => { state.edge = null; });
        }, { passive: true });
    }

    function capture(history) {
        const state = states.get(history);
        const top = history.getBoundingClientRect().top;
        const row = Array.from(history.querySelectorAll("[data-chat-id]"))
            .find(item => item.getBoundingClientRect().bottom > top);

        state.anchor = row ? { id: row.dataset.chatId, top: row.getBoundingClientRect().top - top } : null;
    }

    function adjust(history, mode) {
        const state = states.get(history);
        state.adjusting = true;

        if (mode === "latest") {
            history.scrollTop = history.scrollHeight;
            state.edge = "newer";
        } else if (state.anchor) {
            const row = history.querySelector(`[data-chat-id="${state.anchor.id}"]`);
            if (row)
                history.scrollTop += row.getBoundingClientRect().top - history.getBoundingClientRect().top - state.anchor.top;
            state.edge = null;
        }

        state.anchor = null;
        requestAnimationFrame(() => { state.adjusting = false; });
    }

    function attachComposer(form) {
        form.addEventListener("paste", event => {
            const images = Array.from(event.clipboardData?.files ?? [])
                .filter(file => file.type.startsWith("image/"));
            if (!images.length)
                return;

            event.preventDefault();
            // После отправки или удаления вложения Blazor создаёт новый InputFile.
            const input = form.querySelector('input[type="file"]');
            if (input.disabled)
                return;

            const transfer = new DataTransfer();
            for (const image of images)
                transfer.items.add(image);
            input.files = transfer.files;
            input.dispatchEvent(new Event("change", { bubbles: true }));
        });
    }

    async function preview(input, image) {
        const file = input.files[0];
        if (!file || !/^image\/(jpeg|png|webp|gif)$/.test(file.type))
            return false;

        const url = URL.createObjectURL(file);
        try {
            image.src = url;
            await image.decode();
            return true;
        } catch {
            return false;
        } finally {
            URL.revokeObjectURL(url);
        }
    }

    return { attach, capture, adjust, attachComposer, preview };
})();
