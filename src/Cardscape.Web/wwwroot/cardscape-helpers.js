// Cardscape Web — small browser-side helpers used by Blazor
// pages. Loaded as a regular script (no ES module, no
// bundler) so the wasm runtime can call it via IJSRuntime
// without an interop wrapper.
//
// The `cardscape` global is a small namespace we add
// to the existing window. Future helpers (e.g. clipboard,
// debounce, focus helpers) can hang off the same object.

window.cardscape = window.cardscape || {};

// Clears the framework error banner after navigation. Keeping this
// DOM operation in a named helper avoids dynamic script evaluation and
// remains compatible with a strict `script-src 'self'` policy.
window.cardscape.hideErrorUi = function () {
    var element = document.getElementById('blazor-error-ui');
    if (!element) {
        return;
    }

    element.classList.add('d-none');
    element.style.display = 'none';
};

// copyText: puts `text` on the clipboard. Resolves to false instead of
// throwing when the browser refuses (insecure context, denied permission),
// so callers can leave the value visible for manual copying.
window.cardscape.copyText = async function (text) {
    try {
        await navigator.clipboard.writeText(text ?? '');
        return true;
    } catch {
        return false;
    }
};

// downloadTextFile: writes `content` to a file and triggers
// a browser download. The MIME type is passed through so
// the same helper serves CSV (text/csv) and JSON
// (application/json) downloads. The temporary anchor is
// removed from the DOM after the click so we do not leak
// elements across downloads.
window.cardscape.downloadTextFile = function (fileName, contentType, content) {
    if (!fileName || typeof fileName !== 'string') {
        throw new Error('downloadTextFile: fileName is required');
    }
    var blob = new Blob([content ?? ''], { type: contentType || 'application/octet-stream' });
    var url = URL.createObjectURL(blob);
    var anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName;
    anchor.style.display = 'none';
    document.body.appendChild(anchor);
    anchor.click();
    document.body.removeChild(anchor);
    // Revoke the URL after a short delay so the browser
    // has time to start the download. Revoking synchronously
    // on some browsers aborts the in-flight download.
    setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
};

// downloadFromBytes: BUG-A5-002 — see test-results/beta/reports/A5-card-extras.md.
// Decodes a base64-encoded byte payload (delivered over
// IJSRuntime) into a Blob and triggers a browser save. Used
// by the new CardDetail.razor "Download" buttons for card
// attachments; the API already streams the raw bytes back via
// /api/cards/{id}/attachments/{attId}/download, so this helper
// only handles the JS-side stitching when the bytes are
// shipped through the interop layer (a fallback path for
// browsers that cannot keep <a href="data:…"> in memory).
window.cardscape.downloadFromBytes = function (fileName, contentType, base64) {
    if (!fileName || typeof fileName !== 'string') {
        throw new Error('downloadFromBytes: fileName is required');
    }
    var bytes = atob(base64 || '');
    var buffer = new Uint8Array(bytes.length);
    for (var i = 0; i < bytes.length; i++) {
        buffer[i] = bytes.charCodeAt(i);
    }
    var blob = new Blob([buffer], { type: contentType || 'application/octet-stream' });
    var url = URL.createObjectURL(blob);
    var anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName;
    anchor.style.display = 'none';
    document.body.appendChild(anchor);
    anchor.click();
    document.body.removeChild(anchor);
    setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
};

// blurActive: drops focus from the focused element. Radzen's date picker
// parses typed text on blur only, so Enter in a typed date did nothing;
// blurring on Enter commits it exactly as clicking away would.
window.cardscape.blurActive = function () {
    var element = document.activeElement;
    if (element && typeof element.blur === 'function') {
        element.blur();
    }
};

// registerShortcuts: one keydown listener for the single-key shortcuts.
// Keys typed into a field, or pressed with Ctrl/Alt/Meta, are left alone.
// "/" focuses the visible search box here; "?", "n" and "e" go to .NET.
window.cardscape.registerShortcuts = function (dotnet) {
    if (window.cardscape._shortcuts) {
        return;
    }
    window.cardscape._shortcuts = true;
    document.addEventListener('keydown', function (event) {
        if (event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey || event.isComposing) {
            return;
        }
        var target = event.target;
        var tag = target && target.tagName ? target.tagName.toLowerCase() : '';
        if (tag === 'input' || tag === 'textarea' || tag === 'select' || (target && target.isContentEditable)) {
            return;
        }
        if (event.key === '/') {
            var boxes = document.querySelectorAll('.topbar-search-input');
            for (var i = 0; i < boxes.length; i++) {
                if (boxes[i].offsetParent !== null) {
                    event.preventDefault();
                    boxes[i].focus();
                    return;
                }
            }
            return;
        }
        if (event.key === '?' || event.key === 'n' || event.key === 'e') {
            event.preventDefault();
            dotnet.invokeMethodAsync('OnShortcutAsync', event.key);
        }
    });
};

// blobUrl: an object URL for bytes fetched through the authenticated API
// (attachment thumbnails and image covers). The URL lives for the page.
window.cardscape.blobUrl = function (bytes, mimeType) {
    return URL.createObjectURL(new Blob([bytes], { type: mimeType || 'application/octet-stream' }));
};

window.cardscape.revokeBlobUrl = function (url) {
    URL.revokeObjectURL(url);
};
