// XMLHttpRequest also works in the older TV browsers supported by the player.
window.radioApi = (function () {
    function request(path, payload, callback) {
        var xhr = new XMLHttpRequest();
        xhr.open(payload === null ? "GET" : "POST", "/api/radio/" + path);
        xhr.timeout = 12000;
        xhr.onloadend = function () {
            if (callback)
                callback(xhr.status, xhr.responseText);
        };

        if (payload !== null)
            xhr.setRequestHeader("Content-Type", "application/json");

        xhr.send(payload === null ? null : JSON.stringify(payload));
        return xhr;
    }

    function getJson(path, callback) {
        return request(path, null, function (status, body) {
            if (status !== 200) {
                callback(null);
                return;
            }

            var data;
            try {
                data = JSON.parse(body);
            } catch (error) {
                radioCore.warn("Invalid API response", path);
                callback(null);
                return;
            }

            callback(data);
        });
    }

    return {
        getJson: getJson,
        stream: function (id, callback) {
            return request("songs/" + encodeURIComponent(id) + "/stream", null, callback);
        },
        report: function (payload) {
            request("skip-report", payload, null);
        }
    };
})();
