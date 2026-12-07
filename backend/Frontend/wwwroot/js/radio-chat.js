// ES5 syntax for the same browsers as the radio player.
window.radioChat = (function () {
    var recentLimit = 100;
    var nameKey = "radio.chat.name";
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

    function mount(root) {
        if (!root || root === activeRoot)
            return;

        unmount(activeRoot);
        activeRoot = root;

        var panel = root.querySelector("[data-chat-panel]");
        var log = root.querySelector("[data-chat-log]");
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
        var name = readPreference(nameKey) || "";
        var stream;
        var post;
        var connectionStatus = "Подключение к чату…";
        var sendError = "";

        function renderStatus() {
            status.textContent = sendError || connectionStatus;
        }

        function followsLatest() {
            return log.scrollHeight - log.clientHeight - log.scrollTop < 24;
        }

        function setComposing(active) {
            if (form.hidden === !active)
                return;

            var follow = followsLatest();
            form.hidden = !active;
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

        function closePopup() {
            popup.hidden = true;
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

            if (key === "Escape" && !form.hidden && !event.isComposing) {
                event.preventDefault();
                closeComposer();
                return;
            }

            var target = event.target;
            if (key !== "Enter" || event.defaultPrevented || event.isComposing || event.repeat || panel.hidden ||
                target.isContentEditable || /^(INPUT|BUTTON|TEXTAREA|SELECT|A)$/.test(target.tagName))
                return;

            event.preventDefault();
            focusMessage();
        }

        function onOutsideClick(event) {
            if (!form.hidden && !panel.contains(event.target))
                closeComposer();
        }

        function receive(event) {
            var messages = JSON.parse(event.data);
            var snapshot = event.type === "snapshot";
            var follow = snapshot || followsLatest();

            connectionStatus = "";
            renderStatus();

            if (snapshot)
                log.textContent = "";

            var incoming = document.createDocumentFragment();
            for (var index = 0; index < messages.length; index++) {
                var item = messages[index];
                var line = document.createElement("p");
                var author = document.createElement("strong");
                line.className = "radio-chat-line";
                author.textContent = item.name;
                if (item.isAdmin)
                    author.className = "radio-chat-admin";
                line.appendChild(author);
                line.appendChild(document.createTextNode(": " + item.text));
                incoming.appendChild(line);
            }

            log.appendChild(incoming);
            while (log.children.length > recentLimit)
                log.removeChild(log.firstChild);

            if (follow)
                log.scrollTop = log.scrollHeight;
        }

        toggle.onclick = function () {
            showChat(panel.hidden);
            savePreference(hiddenKey, panel.hidden ? "1" : "0");
        };
        edit.onclick = function () {
            nameInput.value = name;
            nameError.textContent = "";
            popup.hidden = false;
            nameInput.focus();
            nameInput.select();
        };
        cancel.onclick = closePopup;
        popup.onclick = function (event) {
            if (event.target === popup)
                closePopup();
        };
        nameForm.onsubmit = function (event) {
            event.preventDefault();
            var value = nameInput.value.trim();
            if (/^(admin|админ)$/i.test(value) || /[\x00-\x1f\x7f-\x9f]/.test(value)) {
                nameError.textContent = "Выберите другое имя.";
                return;
            }

            name = value;
            savePreference(nameKey, name);
            closePopup();
        };
        panel.onclick = function (event) {
            var target = event.target;
            var scrollbar = target === log && event.clientX >= log.getBoundingClientRect().left + log.clientWidth;
            if (target !== message && !scrollbar && !send.contains(target) && !String(window.getSelection() || ""))
                focusMessage();
        };
        panel.onfocusin = function () { setComposing(true); };
        panel.onfocusout = function (event) {
            if (!panel.contains(event.relatedTarget))
                setComposing(false);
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
            sendError = "Проверяем сообщение…";
            renderStatus();
            request.open("POST", "/api/radio/chat/messages");
            request.setRequestHeader("Content-Type", "application/json");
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
                    422: "Сообщение отклонено модерацией.",
                    429: "Отправлять сообщения можно раз в пять секунд.",
                    503: "Проверка временно недоступна. Попробуйте позже."
                };
                sendError = errors[request.status] || "Не удалось отправить сообщение.";
                renderStatus();
            };
            request.send(JSON.stringify({ name: name, text: text }));
        };

        showChat(readPreference(hiddenKey) !== "1");
        document.addEventListener("keydown", onKeyDown);
        document.addEventListener("click", onOutsideClick);

        if (window.EventSource) {
            stream = new EventSource("/api/radio/chat/stream");
            stream.addEventListener("snapshot", receive);
            stream.addEventListener("messages", receive);
            stream.onerror = function () {
                connectionStatus = "Переподключение к чату…";
                renderStatus();
            };
        } else {
            connectionStatus = "Чат недоступен в этом браузере.";
            renderStatus();
        }

        root.radioChatCleanup = function () {
            document.removeEventListener("keydown", onKeyDown);
            document.removeEventListener("click", onOutsideClick);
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
