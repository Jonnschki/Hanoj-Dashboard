// Service Worker des Life Dashboards: macht die Seite installierbar (Home-Bildschirm) und zeigt Push-Nachrichten.
// Kein Offline-Cache: Die Seiten leben von der Live-Verbindung zum Server (Blazor), alte Stände wären irreführend.
"use strict";

self.addEventListener("install", () => self.skipWaiting());
self.addEventListener("activate", (event) => event.waitUntil(self.clients.claim()));

// Ohne Netz eine verständliche Meldung statt der Browser-Fehlerseite.
self.addEventListener("fetch", (event) => {
    // Nur GET: Formular-Posts (Anmelden, Abmelden) gehen direkt an den Server, ohne Umweg über den Worker.
    if (event.request.mode !== "navigate" || event.request.method !== "GET") return;
    event.respondWith(fetch(event.request).catch(() => new Response(
        "<!DOCTYPE html><html lang=\"de\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
        "<title>Life Dashboard</title><body style=\"font-family:system-ui,sans-serif;padding:32px;text-align:center\">" +
        "<h1 style=\"font-size:20px\">Keine Verbindung zum Server</h1>" +
        "<p>Daheim im WLAN oder mit Tailscale verbunden? Dann erneut versuchen.</p>" +
        "<p><a href=\"/\" onclick=\"location.reload();return false\">Erneut versuchen</a></p></body></html>",
        { headers: { "Content-Type": "text/html; charset=utf-8" } })));
});

self.addEventListener("push", (event) => {
    let data = { title: "Life Dashboard", body: "", url: "/" };
    try { if (event.data) data = Object.assign(data, event.data.json()); } catch { /* Text statt JSON */ }
    event.waitUntil(self.registration.showNotification(data.title, {
        body: data.body,
        icon: "/app-icons/icon-192.png",
        badge: "/app-icons/icon-192.png",
        tag: data.tag || undefined,
        data: { url: data.url || "/" },
    }));
});

self.addEventListener("notificationclick", (event) => {
    event.notification.close();
    const target = new URL(event.notification.data?.url || "/", self.location.origin).href;
    event.waitUntil((async () => {
        const all = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
        for (const client of all) {
            if (new URL(client.url).origin === self.location.origin) {
                await client.focus();
                // navigate() geht nur bei Fenstern, die dieser Worker steuert; sonst bleibt es beim Fokussieren.
                if ("navigate" in client && client.url !== target) await client.navigate(target).catch(() => { });
                return;
            }
        }
        await self.clients.openWindow(target);
    })());
});
