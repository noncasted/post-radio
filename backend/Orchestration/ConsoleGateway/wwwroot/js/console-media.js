// The media helpers of the radio console pages (Radio/Songs.razor, Radio/Images.razor), called as window globals
// through IJSRuntime: file downloads, clipboard read, and the HTTP upload of audio / image files to the
// /console/media/* endpoints (ConsoleMediaEndpoints) with progress reported back to the page.
(() => {
    window.downloadFileFromBase64 = (fileName, base64, mimeType) => {
        const link = document.createElement('a');
        link.href = 'data:' + mimeType + ';base64,' + base64;
        link.download = fileName;
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
    };
    window.downloadFileFromUrl = (url) => {
        const link = document.createElement('a');
        link.href = url;
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
    };
    window.readClipboardText = async () => await navigator.clipboard.readText();
    window.readImageResolutions = (urls) => Promise.all(urls.map(url => new Promise(resolve => {
        const image = new Image();
        const timer = setTimeout(() => {
            finish(null);
            image.removeAttribute('src');
        }, 12000);

        const finish = (resolution) => {
            clearTimeout(timer);
            image.onload = null;
            image.onerror = null;
            resolve(resolution);
        };

        image.onload = () => finish({ width: image.naturalWidth, height: image.naturalHeight });
        image.onerror = () => finish(null);
        image.src = url;
    })));
    window.telegramPhoto = async (url) => {
        const image = new Image();
        image.src = url;
        await image.decode();
        const scale = Math.min(1, 1920 / Math.max(image.naturalWidth, image.naturalHeight));
        const width = Math.max(1, Math.round(image.naturalWidth * scale));
        const height = Math.max(1, Math.round(image.naturalHeight * scale));
        const canvas = document.createElement('canvas');
        canvas.width = Math.max(width, Math.ceil(height / 20));
        canvas.height = Math.max(height, Math.ceil(width / 20));
        const context = canvas.getContext('2d', { alpha: false });
        context.drawImage(image, (canvas.width - width) / 2, (canvas.height - height) / 2, width, height);
        const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg', 0.9));
        return new Uint8Array(await blob.arrayBuffer());
    };

    window.registerImageUploadInput = (inputId, endpoint, dotNetHelper, maxFileSize, maxFileCount) => {
        const input = document.getElementById(inputId);
        if (!input) {
            throw new Error(`Upload input '${inputId}' was not found.`);
        }

        if (input.dataset.imageUploadRegistered === '1') {
            return;
        }

        input.dataset.imageUploadRegistered = '1';
        input.addEventListener('change', async () => {
            const files = Array.from(input.files || []);
            input.value = '';
            await window.uploadImageFiles(files, endpoint, dotNetHelper, maxFileSize, maxFileCount);
        });
    };
    window.uploadImageFiles = async (files, endpoint, dotNetHelper, maxFileSize, maxFileCount) => {
        try {
            const candidates = files.filter(isImageUploadCandidate);
            if (candidates.length === 0) {
                await dotNetHelper.invokeMethodAsync('OnHttpUploadFailed', 'No image files were selected.');
                return;
            }

            if (candidates.length > maxFileCount) {
                await dotNetHelper.invokeMethodAsync('OnHttpUploadFailed', `Too many files selected: ${candidates.length}. Limit is ${maxFileCount}.`);
                return;
            }

            const totalBytes = candidates.reduce((sum, file) => sum + file.size, 0);
            await dotNetHelper.invokeMethodAsync('OnHttpUploadStarted', candidates.length, totalBytes);

            const uploaded = [];
            let failed = 0;
            let completedBytes = 0;
            let firstError = '';

            for (let index = 0; index < candidates.length; index++) {
                const file = candidates[index];

                if (file.size > maxFileSize) {
                    failed++;
                    completedBytes += file.size;
                    firstError ||= `${file.name} is too large.`;
                    await dotNetHelper.invokeMethodAsync('OnHttpUploadProgress', completedBytes, totalBytes, index + 1, candidates.length, file.name);
                    continue;
                }

                try {
                    const key = await uploadOneImage(file, endpoint, (loaded) => {
                        reportUploadProgress(dotNetHelper, completedBytes + loaded, totalBytes, index + 1, candidates.length, file.name);
                    });
                    uploaded.push(key);
                } catch (error) {
                    failed++;
                    firstError ||= `${file.name}: ${error.message || error}`;
                } finally {
                    completedBytes += file.size;
                    await dotNetHelper.invokeMethodAsync('OnHttpUploadProgress', completedBytes, totalBytes, index + 1, candidates.length, file.name);
                }
            }

            await dotNetHelper.invokeMethodAsync('OnHttpUploadCompleted', uploaded, failed, firstError);
        } catch (error) {
            await dotNetHelper.invokeMethodAsync('OnHttpUploadFailed', error.message || String(error));
        }
    };

    const reportUploadProgress = (() => {
        let lastReportAt = 0;
        return (dotNetHelper, bytesDone, totalBytes, fileIndex, fileCount, fileName) => {
            const now = performance.now();
            if (now - lastReportAt < 120 && bytesDone < totalBytes) {
                return;
            }

            lastReportAt = now;
            dotNetHelper.invokeMethodAsync('OnHttpUploadProgress', Math.round(bytesDone), Math.round(totalBytes), fileIndex, fileCount, fileName);
        };
    })();

    const isImageUploadCandidate = (file) => {
        if (file.type && file.type.toLowerCase().startsWith('image/')) {
            return true;
        }

        return /\.(avif|bmp|gif|heic|jpeg|jpg|png|svg|webp)$/i.test(file.name || '');
    };

    const uploadOneImage = (file, endpoint, onProgress) => new Promise((resolve, reject) => {
        const form = new FormData();
        form.append('file', file, file.webkitRelativePath || file.name);

        const request = new XMLHttpRequest();
        request.open('POST', endpoint);
        request.responseType = 'json';
        request.withCredentials = true;
        request.upload.onprogress = (event) => {
            if (event.lengthComputable) {
                onProgress(event.loaded);
            }
        };
        request.onload = () => {
            if (request.status >= 200 && request.status < 300) {
                const key = request.response?.key ?? request.response?.Key;
                if (key) resolve(key);
                else reject(new Error('Missing image key.'));
                return;
            }

            reject(new Error(readUploadError(request)));
        };
        request.onerror = () => reject(new Error('Network error while uploading image.'));
        request.onabort = () => reject(new Error('Upload was aborted.'));
        request.send(form);
    });

    const readUploadError = (request) => {
        try {
            const body = request.responseType === 'json' ? request.response : JSON.parse(request.responseText || '{}');
            return body?.error || `HTTP ${request.status}`;
        } catch {
            return request.responseText || `HTTP ${request.status}`;
        }
    };

    window.registerAudioUploadInput = (inputId, endpoint, dotNetHelper, maxFileSize, maxFileCount) => {
        const input = document.getElementById(inputId);
        if (!input) {
            throw new Error(`Upload input '${inputId}' was not found.`);
        }

        if (input.dataset.audioUploadRegistered === '1') {
            return;
        }

        input.dataset.audioUploadRegistered = '1';
        input.addEventListener('change', async () => {
            const files = Array.from(input.files || []);
            input.value = '';
            await window.uploadAudioFiles(files, endpoint, dotNetHelper, maxFileSize, maxFileCount);
        });
    };

    window.uploadAudioFiles = async (files, endpoint, dotNetHelper, maxFileSize, maxFileCount) => {
        try {
            const candidates = files.filter(isAudioUploadCandidate);
            if (candidates.length === 0) {
                await dotNetHelper.invokeMethodAsync('OnHttpUploadFailed', 'No mp3 files were selected. Name files as {id}.mp3.');
                return;
            }

            if (candidates.length > maxFileCount) {
                await dotNetHelper.invokeMethodAsync('OnHttpUploadFailed', `Too many files selected: ${candidates.length}. Limit is ${maxFileCount}.`);
                return;
            }

            const totalBytes = candidates.reduce((sum, file) => sum + file.size, 0);
            await dotNetHelper.invokeMethodAsync('OnHttpUploadStarted', candidates.length, totalBytes);

            let uploaded = 0;
            let failed = 0;
            let completedBytes = 0;
            let firstError = '';

            for (let index = 0; index < candidates.length; index++) {
                const file = candidates[index];

                if (file.size > maxFileSize) {
                    failed++;
                    completedBytes += file.size;
                    firstError ||= `${file.name} is too large.`;
                    await dotNetHelper.invokeMethodAsync('OnHttpUploadProgress', completedBytes, totalBytes, index + 1, candidates.length, file.name);
                    continue;
                }

                try {
                    await uploadOneAudio(file, endpoint, (loaded) => {
                        reportUploadProgress(dotNetHelper, completedBytes + loaded, totalBytes, index + 1, candidates.length, file.name);
                    });
                    uploaded++;
                } catch (error) {
                    failed++;
                    firstError ||= `${file.name}: ${error.message || error}`;
                } finally {
                    completedBytes += file.size;
                    await dotNetHelper.invokeMethodAsync('OnHttpUploadProgress', completedBytes, totalBytes, index + 1, candidates.length, file.name);
                }
            }

            await dotNetHelper.invokeMethodAsync('OnHttpUploadCompleted', uploaded, failed, firstError);
        } catch (error) {
            await dotNetHelper.invokeMethodAsync('OnHttpUploadFailed', error.message || String(error));
        }
    };

    const isAudioUploadCandidate = (file) => {
        const type = (file.type || '').toLowerCase();
        if (type === 'audio/mpeg' || type === 'audio/mp3' || type === 'application/octet-stream') {
            return /\.mp3$/i.test(file.name || '');
        }

        return /\.mp3$/i.test(file.name || '');
    };

    const uploadOneAudio = (file, endpoint, onProgress) => new Promise((resolve, reject) => {
        const form = new FormData();
        form.append('file', file, file.name);

        const request = new XMLHttpRequest();
        request.open('POST', endpoint);
        request.withCredentials = true;
        request.upload.onprogress = (event) => {
            if (event.lengthComputable) {
                onProgress(event.loaded);
            }
        };
        request.onload = () => {
            if (request.status >= 200 && request.status < 300) {
                resolve();
                return;
            }

            reject(new Error(readUploadError(request)));
        };
        request.onerror = () => reject(new Error('Network error while uploading audio.'));
        request.onabort = () => reject(new Error('Upload was aborted.'));
        request.send(form);
    });
})();
