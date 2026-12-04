// D3: shipper video evidence — MediaRecorder, auto-stop 15s, base64 trả về Blazor.
// isSupported=false → caller fallback input video/* capture (browser kém).
window.vananDeliveryRecorder = (function () {
    var _rec = null, _stream = null, _chunks = [], _mime = null, _timer = null, _done = null;

    function isSupported() {
        return !!(navigator.mediaDevices && navigator.mediaDevices.getUserMedia && window.MediaRecorder);
    }

    function cleanup() {
        if (_timer) { clearTimeout(_timer); _timer = null; }
        if (_stream) { _stream.getTracks().forEach(function (t) { t.stop(); }); _stream = null; }
        _rec = null;
    }

    async function start() {
        if (!isSupported()) return null;
        try {
            _stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' }, audio: true });
            _mime = MediaRecorder.isTypeSupported('video/mp4') ? 'video/mp4' : 'video/webm';
            _chunks = [];
            _rec = new MediaRecorder(_stream, { mimeType: _mime, videoBitsPerSecond: 1500000 });
            _rec.ondataavailable = function (e) { if (e.data && e.data.size > 0) _chunks.push(e.data); };
            _done = new Promise(function (res) { _rec.onstop = res; });
            _rec.start();
            _timer = setTimeout(function () { try { _rec && _rec.state !== 'inactive' && _rec.stop(); } catch (e) { } }, 15000);
            return _mime;
        } catch (e) { cleanup(); return null; }
    }

    async function stop() {
        if (!_rec) return null;
        try {
            if (_rec.state !== 'inactive') _rec.stop();
            await _done;
            var blob = new Blob(_chunks, { type: _mime });
            var buf = new Uint8Array(await blob.arrayBuffer());
            var bin = '';
            for (var i = 0; i < buf.length; i += 8192)
                bin += String.fromCharCode.apply(null, buf.subarray(i, i + 8192));
            return { base64: btoa(bin), mimeType: _mime };
        } finally { cleanup(); }
    }

    return { isSupported: isSupported, start: start, stop: stop };
})();
