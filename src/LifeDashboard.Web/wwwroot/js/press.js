// Sichtbares Feedback für Knöpfe, auf allen Geräten:
// - Drücken: Knopf wird sofort kleiner/dunkler (Klasse is-pressed, auch auf dem iPhone, wo :active sonst nicht greift)
//   und eine Welle läuft vom Finger bzw. Mauszeiger aus.
// - Warten: Dauert die Antwort vom Server länger als einen Moment, erscheint ein Kreisel (Klasse is-waiting),
//   bis die Seite sich ändert und der Knopf wieder frei ist. Komponenten können zusätzlich aria-busy="true" setzen.
(() => {
    const selector = '.btn, .link-button';
    const minPressed = 160;   // ms: so lange bleibt der gedrückte Zustand mindestens sichtbar
    const maxWaiting = 10000; // ms: spätestens dann verschwindet der Kreisel wieder

    // iOS Safari wendet :active nur an, wenn auf Touch-Ereignisse gehört wird.
    document.addEventListener('touchstart', () => { }, { passive: true });

    document.addEventListener('pointerdown', event => {
        const button = event.target instanceof Element ? event.target.closest(selector) : null;
        if (!button || button.disabled) {
            return;
        }

        const pressedAt = performance.now();
        button.classList.add('is-pressed');
        ripple(button, event);

        const release = () => {
            const rest = Math.max(0, minPressed - (performance.now() - pressedAt));
            setTimeout(() => button.classList.remove('is-pressed'), rest);
            window.removeEventListener('pointerup', release);
            window.removeEventListener('pointercancel', release);
        };
        window.addEventListener('pointerup', release);
        window.addEventListener('pointercancel', release);
    }, { passive: true });

    document.addEventListener('click', event => {
        const button = event.target instanceof Element ? event.target.closest('button.btn') : null;
        if (!button || button.disabled) {
            return;
        }

        waitForUpdate(button);
    });

    function ripple(button, event) {
        if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
            return;
        }

        const rect = button.getBoundingClientRect();
        const size = Math.max(rect.width, rect.height) * 2;
        const wave = document.createElement('span');
        wave.className = 'ripple';
        wave.style.width = wave.style.height = `${size}px`;
        wave.style.left = `${event.clientX - rect.left - size / 2}px`;
        wave.style.top = `${event.clientY - rect.top - size / 2}px`;
        button.appendChild(wave);
        wave.addEventListener('animationend', () => wave.remove());
    }

    // Kreisel, bis Blazor (oder ein Formular-Post) die Seite ändert. Der Kreisel selbst wird erst nach kurzer
    // Verzögerung sichtbar (CSS), schnelle Aktionen flackern also nicht.
    function waitForUpdate(button) {
        button.classList.add('is-waiting');
        let done = false;
        const finish = () => {
            if (done) {
                return;
            }

            done = true;
            observer.disconnect();
            clearTimeout(timer);
            button.classList.remove('is-waiting');
        };
        const observer = new MutationObserver(mutations => {
            // Eigene Änderungen (Welle, Klassen) zählen nicht als Antwort. Solange der Knopf gesperrt ist
            // (Komponente arbeitet noch), weiter warten.
            if (!button.isConnected || (mutations.some(m => !isOwn(m)) && !button.disabled)) {
                finish();
            }
        });
        observer.observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true });
        const timer = setTimeout(finish, maxWaiting);
    }

    function isOwn(mutation) {
        if (mutation.type === 'attributes' && mutation.attributeName === 'class') {
            return true;
        }

        if (mutation.type === 'childList') {
            const nodes = [...mutation.addedNodes, ...mutation.removedNodes];
            return nodes.length > 0 && nodes.every(n => n instanceof Element && n.classList.contains('ripple'));
        }

        return false;
    }
})();
