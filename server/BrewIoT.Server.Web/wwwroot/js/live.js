const controller = document.getElementById("controller");
const live = document.getElementById("live");
let stream, watchdog;
function subscribe() {
    clearTimeout(watchdog);
    stream?.close();
    live.textContent = stream ? "Stale · Reconnecting" : "Connecting…";
    const current = new EventSource("/?handler=Watch&id=" + encodeURIComponent(controller.value));
    stream = current;
    current.onmessage = event => {
        if (stream !== current) return;
        clearTimeout(watchdog);
        live.textContent = event.data;
        watchdog = setTimeout(subscribe, 25000);
    };
    current.onerror = () => {
        if (stream !== current) return;
        clearTimeout(watchdog);
        live.textContent = current.readyState === EventSource.CLOSED
            ? "Stale · Sign in again" : "Stale · Reconnecting";
    };
}
controller.addEventListener("change", subscribe);
window.addEventListener("pagehide", () => { clearTimeout(watchdog); stream?.close(); });
window.addEventListener("pageshow", subscribe);
