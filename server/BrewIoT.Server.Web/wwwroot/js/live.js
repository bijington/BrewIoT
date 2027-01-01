const controller = document.getElementById("controller");
const field = id => document.getElementById(id);
function render(data) {
    for (const key of ["State", "Batch", "Stage", "Temperatures", "Outputs", "Command"])
        field(key).textContent = data[key] || "";
    if (!field("JobId")) return;
    field("JobId").value = data.JobId || "";
    for (const key of ["Pause", "Resume", "Cancel"]) field(key).disabled = !data[key];
}
field("job").addEventListener("submit", event => {
    if (event.submitter?.value === "cancel" && !confirm("Request cancellation? Offline controllers may continue until they reconnect."))
        event.preventDefault();
});
let stream, watchdog;
function armWatchdog() {
    clearTimeout(watchdog);
    watchdog = setTimeout(subscribe, 25000);
}
function subscribe() {
    clearTimeout(watchdog);
    stream?.close();
    render({State: stream ? "Stale · Reconnecting" : "Connecting…"});
    const current = new EventSource("/?handler=Watch&id=" + encodeURIComponent(controller.value));
    stream = current;
    armWatchdog();
    current.onmessage = event => {
        if (stream !== current) return;
        armWatchdog();
        render(JSON.parse(event.data));
    };
    current.onerror = () => {
        if (stream !== current) return;
        if (current.readyState === EventSource.CLOSED) clearTimeout(watchdog);
        else armWatchdog();
        render({State: current.readyState === EventSource.CLOSED
            ? "Stale · Sign in again" : "Stale · Reconnecting"});
    };
}
controller.addEventListener("change", subscribe);
window.addEventListener("pagehide", () => { clearTimeout(watchdog); stream?.close(); });
window.addEventListener("pageshow", subscribe);
