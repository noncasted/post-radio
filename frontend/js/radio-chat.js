// ES5 syntax for the same browsers as the radio player.
window.radioChat = (function () {
    var nameKey = "radio.chat.name";
    var promptedKey = "radio.chat.namePrompted";
    var hiddenKey = "radio.chat.hidden";
    var activeRoot;

    function readPreference(key) {
        try { return window.localStorage.getItem(key); }
        catch (error) { return null; }
    }

    function savePreference(key, value) {
        try { window.localStorage.setItem(key, value); }
        catch (error) { /* The preference still applies until the page closes. */ }
    }

    function mount(root, notify) {
        if (!root || root === activeRoot)
            return;

        unmount(activeRoot);
        activeRoot = root;

        var panel = root.querySelector("[data-chat-panel]");
        var online = root.querySelector("[data-chat-online]");
        var log = root.querySelector("[data-chat-log]");
        var coarsePointer = window.matchMedia && window.matchMedia("(pointer: coarse)");
        var history = window.radioChatHistory(log);
        var toggle = root.querySelector("[data-chat-toggle]");
        var edit = root.querySelector("[data-chat-edit]");
        var form = root.querySelector("[data-chat-form]");
        var message = root.querySelector("[data-chat-message]");
        var send = form.querySelector("button");
        var status = root.querySelector("[data-chat-status]");
        var popup = root.querySelector("[data-chat-popup]");
        var nameForm = root.querySelector("[data-chat-name-form]");
        var nameInput = root.querySelector("[data-chat-name]");
        var nameError = root.querySelector("[data-chat-name-error]");
        var cancel = root.querySelector("[data-chat-cancel]");
        var save = nameForm.querySelector('button[type="submit"]');
        var name = readPreference(nameKey);
        var prompted = false;
        var returnToMessage = false;
        var stream;
        var reconnectTimer;
        var post;
        var connectionStatus = "Подключение к чату…";
        var sendError = "";

        if (!name || window.radioChatNames.isReserved(name)) {
            name = window.radioChatNames.generate();
            savePreference(nameKey, name);
        }

        function currentName() {
            var storedName = readPreference(nameKey);
            return storedName && !window.radioChatNames.isReserved(storedName) ? storedName : name;
        }

        function renderStatus() {
            status.textContent = sendError || connectionStatus;
        }

        function setComposing(active) {
            if (panel.classList.contains("is-composing") === active)
                return;

            var follow = history.followsLatest();
            if (active)
                panel.classList.add("is-composing");
            else
                panel.classList.remove("is-composing");

            if (follow)
                log.scrollTop = log.scrollHeight;
        }

        function focusMessage() {
            setComposing(true);
            message.focus();
        }

        function closeComposer() {
            if (panel.contains(document.activeElement))
                document.activeElement.blur();

            setComposing(false);
        }

        function showChat(visible) {
            if (!visible)
                closeComposer();

            panel.hidden = !visible;
            toggle.setAttribute("aria-expanded", visible ? "true" : "false");
            var label = visible ? "Скрыть чат" : "Показать чат";
            toggle.setAttribute("aria-label", label);
            toggle.title = label;
            toggle.querySelector("[data-chat-toggle-mark]").setAttribute("d", visible ? "M9 12h7" : "M9 12h7 M12.5 8.5v7");
            if (visible)
                log.scrollTop = log.scrollHeight;
        }

        function openName(fromMessage) {
            prompted = true;
            savePreference(promptedKey, "1");
            returnToMessage = fromMessage;
            nameInput.value = currentName();
            nameError.textContent = "";
            popup.hidden = false;
            nameInput.focus();
            nameInput.select();
        }

        function promptName() {
            if (prompted || readPreference(promptedKey) === "1")
                return false;

            openName(true);
            return true;
        }

        function closePopup() {
            popup.hidden = true;
            if (returnToMessage)
                focusMessage();
            else
                edit.focus();
        }

        function onKeyDown(event) {
            var key = event.key || ({ 13: "Enter", 27: "Escape", 9: "Tab" })[event.keyCode];

            if (!popup.hidden) {
                if (key === "Escape") {
                    event.preventDefault();
                    closePopup();
                }

                if (key === "Tab" && event.shiftKey && document.activeElement === nameInput) {
                    event.preventDefault();
                    save.focus();
                } else if (key === "Tab" && !event.shiftKey && document.activeElement === save) {
                    event.preventDefault();
                    nameInput.focus();
                }

                return;
            }

            if (key === "Escape" && panel.classList.contains("is-composing") && !event.isComposing) {
                event.preventDefault();
                closeComposer();
                return;
            }

            var target = event.target;
            if (key !== "Enter" || event.defaultPrevented || event.isComposing || event.repeat || panel.hidden ||
                target.isContentEditable || /^(INPUT|BUTTON|TEXTAREA|SELECT|A)$/.test(target.tagName))
                return;

            event.preventDefault();
            if (!promptName())
                focusMessage();
        }

        function onPanelFocusIn() {
            setComposing(true);
        }

        function onPanelFocusOut(event) {
            if (!panel.contains(event.relatedTarget))
                setComposing(false);
        }

        function onOutsideClick(event) {
            if (panel.classList.contains("is-composing") && !panel.contains(event.target) && !popup.contains(event.target))
                closeComposer();
        }

        function receive(event) {
            history.receive(JSON.parse(event.data), event.type === "snapshot");
            connectionStatus = "";
            renderStatus();
        }

        toggle.onclick = function () {
            showChat(panel.hidden);
            savePreference(hiddenKey, panel.hidden ? "1" : "0");
        };
        edit.onclick = function () { openName(false); };
        message.onclick = function () { promptName(); };
        cancel.onclick = closePopup;
        popup.onclick = function (event) {
            if (event.target === popup)
                closePopup();
        };
        nameForm.onsubmit = function (event) {
            event.preventDefault();
            var value = nameInput.value.trim();
            if (!value) {
                nameError.textContent = "Введите имя.";
                return;
            }

            if (window.radioChatNames.isReserved(value)) {
                nameError.textContent = "Имя не может содержать «Админ» или «Admin».";
                return;
            }

            if (/[\x00-\x1f\x7f-\x9f]/.test(value)) {
                nameError.textContent = "Выберите другое имя.";
                return;
            }

            name = value;
            savePreference(nameKey, name);
            closePopup();
        };
        panel.onclick = function (event) {
            var target = event.target;
            if (target === message || send.contains(target) || target.tagName === "IMG" || target.tagName === "A")
                return;

            if (event.pointerType === "touch" || (coarsePointer && coarsePointer.matches)) {
                closeComposer();
                return;
            }

            var scrollbar = target === log && event.clientX >= log.getBoundingClientRect().left + log.clientWidth;
            if (!scrollbar && !String(window.getSelection() || ""))
                focusMessage();
        };
        form.onsubmit = function (event) {
            event.preventDefault();
            var text = message.value.trim();
            if (!text || post)
                return;

            var request = new XMLHttpRequest();
            post = request;
            focusMessage();
            send.disabled = true;
            sendError = "";
            renderStatus();
            request.open("POST", "/api/radio/chat/messages");
            request.setRequestHeader("Content-Type", "application/json");
            request.setRequestHeader("X-Radio-Client-Id", window.radioPresence.clientId());
            request.timeout = 15000;
            request.onloadend = function () {
                post = null;
                send.disabled = false;
                if (request.status === 204) {
                    sendError = "";
                    if (message.value.trim() === text)
                        message.value = "";
                    renderStatus();
                    return;
                }

                var errors = {
                    400: "Проверьте имя и текст сообщения.",
                    422: request.responseText === "symbol_art"
                        ? "Большие рисунки из символов запрещены."
                        : "Ссылки в имени и сообщениях запрещены.",
                    429: "Отправлять сообщения можно раз в пять секунд."
                };
                sendError = errors[request.status] || "Не удалось отправить сообщение.";
                renderStatus();
            };
            request.send(JSON.stringify({ name: currentName(), text: text }));
        };

        showChat(readPreference(hiddenKey) !== "1");
        panel.addEventListener("focusin", onPanelFocusIn);
        panel.addEventListener("focusout", onPanelFocusOut);
        document.addEventListener("keydown", onKeyDown);
        document.addEventListener("click", onOutsideClick);

        function connect() {
            stream = new EventSource("/api/radio/chat/stream");
            stream.addEventListener("snapshot", receive);
            stream.addEventListener("messages", receive);
            stream.addEventListener("online", function (event) {
                online.textContent = "сейчас онлайн: " + event.data;
            });
            stream.onerror = function () {
                stream.close();
                online.textContent = "";
                connectionStatus = "";
                renderStatus();
                notify("Связь с чатом прервалась. Повторим через 5 секунд.");
                reconnectTimer = window.setTimeout(connect, 5000);
            };
        }

        if (window.EventSource) {
            connect();
        } else {
            connectionStatus = "Чат недоступен в этом браузере.";
            renderStatus();
        }

        root.radioChatCleanup = function () {
            panel.removeEventListener("focusin", onPanelFocusIn);
            panel.removeEventListener("focusout", onPanelFocusOut);
            document.removeEventListener("keydown", onKeyDown);
            document.removeEventListener("click", onOutsideClick);
            history.dispose();
            window.clearTimeout(reconnectTimer);
            if (stream)
                stream.close();
            if (post)
                post.abort();
        };
    }

    function unmount(root) {
        if (!root || root !== activeRoot)
            return;

        root.radioChatCleanup();
        activeRoot = null;
    }

    return { mount: mount, unmount: unmount };
})();
