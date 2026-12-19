// ES5 syntax for the same browsers as the radio player.
window.radioChatHistory = function (log) {
    var recentLimit = 100;
    var receivedHistory = false;
    var viewportHeight = log.clientHeight;
    var followingLatest = followsLatest();
    var resizeObserver;

    function followsLatest() {
        return log.scrollHeight - log.clientHeight - log.scrollTop < 24;
    }

    function onScroll() {
        if (log.clientHeight === viewportHeight)
            followingLatest = followsLatest();
    }

    function onResize() {
        var height = log.clientHeight;
        if (height === viewportHeight)
            return;

        viewportHeight = height;
        if (followingLatest)
            log.scrollTop = log.scrollHeight;
    }

    if (window.ResizeObserver) {
        resizeObserver = new ResizeObserver(onResize);
        resizeObserver.observe(log);
        log.addEventListener("scroll", onScroll);
    }

    function dispose() {
        if (!resizeObserver)
            return;

        resizeObserver.disconnect();
        log.removeEventListener("scroll", onScroll);
    }

    function receive(messages, snapshot) {
        var follow = !receivedHistory || followsLatest();

        receivedHistory = true;

        if (snapshot) {
            replaceHistory(messages);
        } else {
            var incoming = document.createDocumentFragment();
            for (var index = 0; index < messages.length; index++)
                incoming.appendChild(renderMessage(messages[index]));
            log.appendChild(incoming);
        }

        while (log.children.length > recentLimit)
            log.removeChild(log.firstChild);

        if (follow)
            log.scrollTop = log.scrollHeight;
    }

    function replaceHistory(messages) {
        var line = log.firstElementChild;
        for (var index = 0; index < messages.length; index++) {
            var item = messages[index];
            while (line && Number(line.getAttribute("data-chat-id")) < item.id) {
                var removed = line;
                line = line.nextElementSibling;
                log.removeChild(removed);
            }

            if (line && Number(line.getAttribute("data-chat-id")) === item.id)
                line = line.nextElementSibling;
            else
                log.insertBefore(renderMessage(item), line);
        }

        while (line) {
            var obsolete = line;
            line = line.nextElementSibling;
            log.removeChild(obsolete);
        }
    }

    function renderMessage(item) {
        var line = document.createElement("p");
        var time = document.createElement("time");
        var author = document.createElement("strong");
        line.className = "radio-chat-line";
        line.setAttribute("data-chat-id", item.id);
        time.className = "radio-chat-time";
        time.dateTime = item.sentAt;
        time.textContent = new Date(item.sentAt).toLocaleTimeString("ru-RU", {
            hour: "2-digit",
            minute: "2-digit",
            hour12: false
        });
        author.textContent = item.name;
        if (item.isAdmin)
            author.className = "radio-chat-admin";
        line.appendChild(time);
        line.appendChild(document.createTextNode(" "));
        line.appendChild(author);
        line.appendChild(document.createTextNode(item.text));
        if (item.isAdmin && item.hasImage)
            line.appendChild(renderImage(item));
        return line;
    }

    function renderImage(item) {
        var link = document.createElement("a");
        var image = document.createElement("img");
        link.href = "/api/radio/chat/messages/" + item.id + "/image";
        link.target = "_blank";
        link.rel = "noopener";
        image.className = "radio-chat-image";
        image.alt = "Изображение от " + item.name;
        image.loading = "lazy";
        image.onerror = function () {
            // После быстрой перезагрузки страницы общий лимит запросов может исчерпаться на пять секунд.
            image.onerror = null;
            window.setTimeout(function () {
                if (log.contains(image))
                    image.src = link.href;
            }, 5000);
        };
        image.src = link.href;
        link.appendChild(image);
        return link;
    }

    return { receive: receive, followsLatest: followsLatest, dispose: dispose };
};
