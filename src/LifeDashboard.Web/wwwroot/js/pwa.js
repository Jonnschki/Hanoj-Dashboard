// Home-Bildschirm-App: Service Worker, ruhiges Wiederverbinden nach dem Aufwecken, Push-Anmeldung.
"use strict";
(() => {
    let registration = null;
    let serverKey = null;
    let dotnet = null;
    let reconnectState = "hide";

    const isStandalone = () => window.matchMedia("(display-mode: standalone)").matches || navigator.standalone === true;
    const isIos = () => /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
    const pushSupported = () => "serviceWorker" in navigator && "PushManager" in window && "Notification" in window;

    if ("serviceWorker" in navigator) {
        navigator.serviceWorker.register("/sw.js", { scope: "/" })
            .then((reg) => { registration = reg; })
            .catch((err) => console.warn("Service Worker nicht registriert:", err));
    }

    // ---------- Verbindung zum Server ----------
    // Nach dem Sperren des Handys ist die Live-Verbindung oft weg. Statt eines Hinweises: still neu verbinden,
    // und wenn die Sitzung auf dem Server nicht mehr existiert, die Seite neu laden.
    // Gibt es die alte Sitzung nicht mehr, zuerst den gespeicherten Seitenzustand fortsetzen (.NET 10, resumeCircuit),
    // erst wenn das nicht geht neu laden.
    let recovering = false;
    async function recover() {
        if (recovering) return;
        if (reconnectState === "rejected" || reconnectState === "resume-failed") {
            location.reload();
            return;
        }
        const blazor = window.Blazor;
        if ((reconnectState !== "failed" && reconnectState !== "paused") || !blazor?.reconnect) return;
        recovering = true;
        try {
            const ok = (reconnectState === "failed" && await blazor.reconnect())
                || (typeof blazor.resumeCircuit === "function" && await blazor.resumeCircuit());
            if (!ok) location.reload();
        } catch {
            location.reload();
        } finally {
            recovering = false;
        }
    }

    function watchReconnect() {
        const modal = document.getElementById("components-reconnect-modal");
        if (!modal) return;
        modal.addEventListener("components-reconnect-state-changed", (e) => {
            reconnectState = e.detail?.state ?? "hide";
            if (document.visibilityState === "visible") recover();
        });
    }

    document.addEventListener("visibilitychange", () => {
        if (document.visibilityState === "visible") recover();
    });
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", watchReconnect);
    else watchReconnect();

    // ---------- Push ----------
    async function key() {
        if (serverKey) return serverKey;
        const response = await fetch("/push/schluessel", { credentials: "same-origin" });
        if (!response.ok) throw new Error("Schlüssel nicht verfügbar");
        serverKey = await response.text();
        return serverKey;
    }

    function toBytes(base64url) {
        const s = base64url.replace(/-/g, "+").replace(/_/g, "/");
        const raw = atob(s + "=".repeat((4 - (s.length % 4)) % 4));
        return Uint8Array.from(raw, (c) => c.charCodeAt(0));
    }

    /** Nie auf serviceWorker.ready warten: schlägt die Registrierung fehl, würde das ewig hängen. */
    async function currentSubscription() {
        const reg = registration ?? await navigator.serviceWorker.getRegistration("/");
        if (!reg) return undefined;
        registration = reg;
        return reg.pushManager.getSubscription();
    }

    window.ldPwa = {
        /** Zustand für die Einstellungen-Seite. */
        async status() {
            const result = {
                supported: pushSupported(),
                standalone: isStandalone(),
                ios: isIos(),
                permission: "Notification" in window ? Notification.permission : "unsupported",
                endpoint: null,
                workerMissing: false,
            };
            if (result.supported) {
                try {
                    key().catch(() => { });
                    const sub = await currentSubscription();
                    if (sub === undefined) {
                        result.supported = false;
                        result.workerMissing = true;
                    } else {
                        result.endpoint = sub?.endpoint ?? null;
                    }
                } catch {
                    result.supported = false;
                    result.workerMissing = true;
                }
            }
            return result;
        },

        attach(ref) { dotnet = ref; },
        detach() { dotnet = null; },

        /** Läuft direkt im Klick (nicht über den Server), sonst verweigert Safari die Erlaubnis-Abfrage. */
        enable(button) {
            // Ohne aktiven Service Worker (erster Besuch, Worker installiert sich noch) schlägt subscribe() immer fehl.
            if (!pushSupported() || !registration?.active || !serverKey) {
                dotnet?.invokeMethodAsync("PushChanged", "Push ist hier noch nicht bereit. Seite neu laden und erneut tippen.");
                return;
            }
            if (button) button.disabled = true;
            const options = { userVisibleOnly: true, applicationServerKey: toBytes(serverKey) };
            // subscribe() direkt im Klick aufrufen (Safari braucht die Geste für die Erlaubnis-Abfrage).
            registration.pushManager.subscribe(options)
                .catch(async (err) => {
                    // Altes Abo mit anderem Server-Schlüssel (z. B. nach neuen Schlüsseln): abmelden und neu anmelden.
                    // Die Erlaubnis ist dann schon erteilt, die Klick-Geste wird nicht mehr gebraucht.
                    const old = err?.name === "InvalidStateError" ? await registration.pushManager.getSubscription() : null;
                    if (!old) throw err;
                    await old.unsubscribe();
                    return registration.pushManager.subscribe(options);
                })
                .then((sub) => fetch("/push/abo", {
                    method: "POST",
                    credentials: "same-origin",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(sub.toJSON()),
                }))
                .then((response) => {
                    if (!response.ok) throw new Error("HTTP " + response.status);
                    dotnet?.invokeMethodAsync("PushChanged", "Benachrichtigungen auf diesem Gerät sind aktiv.");
                })
                .catch((err) => {
                    const denied = "Notification" in window && Notification.permission === "denied";
                    dotnet?.invokeMethodAsync("PushChanged", denied
                        ? "Benachrichtigungen sind für das Dashboard blockiert. In den Geräte-Einstellungen erlauben."
                        : "Anmelden für Benachrichtigungen fehlgeschlagen: " + err.message);
                })
                .finally(() => { if (button) button.disabled = false; });
        },

        /** Wirft nie: ein Fehler hier würde sonst die Live-Verbindung der Seite beenden. */
        async disable() {
            try {
                const sub = await currentSubscription();
                if (!sub) return;
                await fetch("/push/abo/entfernen", {
                    method: "POST",
                    credentials: "same-origin",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify({ endpoint: sub.endpoint }),
                }).catch(() => { });
                await sub.unsubscribe();
            } catch (err) {
                console.warn("Push-Abmeldung fehlgeschlagen:", err);
            }
        },
    };
})();
