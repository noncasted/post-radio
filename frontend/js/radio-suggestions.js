(function () {
    var dialog = document.getElementById("suggestion");
    var music = document.getElementById("suggestion-music");
    var image = document.getElementById("suggestion-image");
    var types = dialog.querySelectorAll(".suggestion-types button");
    var link = music.querySelector("input");
    var picker = image.querySelector("input");
    var drop = image.querySelector(".suggestion-drop");
    var caption = drop.querySelector("span");
    var prompt = caption.textContent;
    var remove = image.querySelector("[data-remove]");
    var status = dialog.querySelector("[role=status]");
    var file;
    var sending = false;

    function selectFile(value) {
        file = value;
        picker.value = "";
        status.textContent = "";
        remove.hidden = !file;
        caption.textContent = file ? file.name : prompt;
    }

    function choose(files) {
        if (sending || !files.length)
            return;

        if (files.length !== 1 || !files[0].size || files[0].size > 10 * 1024 * 1024) {
            selectFile(null);
            status.textContent = "Выберите одну непустую картинку до 10 МБ.";
            return;
        }
        if (!/\.(jpe?g|png|webp)$/i.test(files[0].name)) {
            selectFile(null);
            status.textContent = "Выберите картинку JPG, PNG или WebP.";
            return;
        }
        selectFile(files[0]);
    }

    function switchType() {
        music.hidden = this.value !== "music";
        image.hidden = !music.hidden;
        status.textContent = "";
        for (var i = 0; i < types.length; i++)
            types[i].setAttribute("aria-pressed", String(types[i] === this));
    }

    document.getElementById("suggest").onclick = function () {
        if (dialog.showModal)
            dialog.showModal();
        else
            dialog.setAttribute("open", "");
    };
    dialog.querySelector("[data-close]").onclick = function () {
        if (dialog.close)
            dialog.close();
        else
            dialog.removeAttribute("open");
    };
    for (var i = 0; i < types.length; i++)
        types[i].onclick = switchType;

    link.oninput = function () { status.textContent = ""; };
    remove.onclick = function () { selectFile(null); };
    picker.onchange = function () { choose(picker.files); };
    drop.ondragover = function (event) {
        event.preventDefault();
        drop.classList.add("dragging");
    };
    drop.ondragleave = function () { drop.classList.remove("dragging"); };
    drop.ondrop = function (event) {
        event.preventDefault();
        drop.classList.remove("dragging");
        choose(event.dataTransfer.files);
    };

    function setSending(form, value) {
        sending = value;
        var controls = dialog.querySelectorAll("input, button:not([data-close])");
        for (var i = 0; i < controls.length; i++)
            controls[i].disabled = value;

        form.querySelector("[type=submit]").textContent = value ? "Отправляем…" : "Отправить";
    }

    music.onsubmit = image.onsubmit = function (event) {
        event.preventDefault();
        var form = this;
        if (sending || form.hidden)
            return;

        var url = link.value.trim();
        if (form === music && !/^https?:\/\//i.test(url)) {
            status.textContent = "Укажите ссылку с http:// или https://.";
            link.focus();
            return;
        }
        if (form === image && !file) {
            status.textContent = "Выберите картинку.";
            picker.focus();
            return;
        }

        var request = new XMLHttpRequest();
        request.open("POST", "/api/radio/suggestions/" + (form === music ? "music" : "image"));
        request.timeout = 120000;
        setSending(form, true);
        status.textContent = "";
        request.onloadend = function () {
            setSending(form, false);
            if (request.status === 201) {
                if (form === music)
                    link.value = "";
                else
                    selectFile(null);
                status.textContent = "Спасибо! Заявка отправлена на рассмотрение.";
                return;
            }

            var errors = {
                400: "Проверьте ссылку.",
                413: "Размер заявки превышает лимит.",
                415: "Не удалось распознать формат картинки.",
                429: "Слишком много заявок. Попробуйте через минуту."
            };
            status.textContent = errors[request.status] || "Не удалось отправить заявку. Попробуйте позже.";
        };
        request.send(form === music ? url : file);
    };
})();
