// Starts the reading pages' JavaScript without a Blazor circuit. The reading pages are static SSR
// (App.razor marks the document data-render="static"), so nothing runs their OnAfterRenderAsync:
// shell.js and post.js, which interactive pages start over JS interop, are started here, once
// for each document (a static document loads no blazor.web.js, so every link loads a new one).
// The theme switch is a Blazor @onclick on interactive pages; on static pages this module
// handles its click instead. On interactive pages (admin, editor) the module does nothing.
import * as shell from "./shell.js";

const root = document.documentElement;
const labels = { light: "Light", dark: "Dark", system: "System" };

if (root.dataset.render === "static") {
    // The theme switch: one delegated listener for the document's lifetime.
    document.addEventListener("click", (event) => {
        if (event.target.closest(".theme-switch")) {
            showThemeMode(shell.cycleTheme() ?? shell.currentMode());
        }
    });

    // A document restored from the back/forward cache has the theme and sidebar state it had when
    // it was left, which may no longer be the saved one. Only those two are put back: running boot
    // again would stack listeners, and the rest of the page is restored as it was left.
    window.addEventListener("pageshow", (event) => {
        if (event.persisted) {
            showSavedState();
        }
    });
    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", boot);
    } else {
        boot();
    }
}

// The page's JavaScript is ready once this has run: data-interactive="on" is the signal the
// end-to-end tests wait for (shell.init marks it itself only on interactive pages).
async function boot() {
    try {
        shell.init(false);
        showSavedState();

        if (document.querySelector(".markdown-body")) {
            await import("./post.js");
            const post = window.blogPost;
            post.highlightAll();
            post.decorateImages();
            post.scrollToHash();
            if (document.querySelector(".toc__link")) {
                post.initScrollSpy();
                post.initContentsPanel();
            }
        }
    } catch (error) {
        // A script that cannot load (blocked, stale after a deploy, a network error) or one that throws
        // must not leave the page half started with the cause unobserved: it is logged, and the page
        // still counts as started, so the shell the first part of boot() set up stays usable.
        console.error("static-glue: starting the page's scripts failed", error);
    } finally {
        root.dataset.interactive = "on";
    }
}

function showSavedState() {
    shell.restoreSavedState();
    showThemeMode(shell.currentMode());
}

// WORKAROUND(W-086, Blazor): a static page has no circuit to re-render the theme switch, so script writes its data-mode, title and label
// The switch's state as the Blazor component renders it: the data-mode that picks the icon, the
// title and the label. The server always renders "System"; the stored preference is shown here.
function showThemeMode(mode) {
    const text = `Theme: ${labels[mode] ?? labels.system}`;
    for (const button of document.querySelectorAll(".theme-switch")) {
        button.dataset.mode = mode;
        button.title = text;
        const label = button.querySelector(".label");
        if (label) label.textContent = text;
    }
}
// END WORKAROUND(W-086)
