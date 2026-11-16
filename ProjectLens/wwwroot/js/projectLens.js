/* ============================================
   ProjectLens UI Helpers
   Nike / Linear Inspired Interactions
============================================ */


window.projectLensUi = {
    revealWbsImportFeedback: function (feedback) {
        if (!feedback?.isConnected || !feedback.classList.contains("wi-notice")) return;
        const body = feedback.closest(".wi-body");
        if (!body) return;
        const top = body.scrollTop + feedback.getBoundingClientRect().top - body.getBoundingClientRect().top - 8;
        body.scrollTo({ top: Math.max(0, top), behavior: "instant" });
        feedback.focus({ preventScroll: true });
    },
    focusWbsTaskProfileButton: async function (gridId, projectId, taskId) {
        if (!Number.isInteger(projectId) || !Number.isInteger(taskId)) return;
        const deadline = Date.now() + 1000;
        do {
            const grid = document.getElementById(gridId);
            if (!grid?.closest('.task-details-page') || Number(grid.dataset.wbsProjectId) !== projectId) return;
            const button = grid.querySelector(`button[data-wbs-task-profile="${taskId}"]`);
            if (!document.querySelector('.wbs-task-profile-dialog') && button && !button.disabled) {
                button.focus({ preventScroll: true });
                return;
            }
            await new Promise(resolve => setTimeout(resolve, 20));
        } while (Date.now() < deadline);
    },
    // Progress navigation does not edit saved task data.
    captureWbsProgressScroll: function (root) {
        return {
            phaseTop: root?.querySelector(".wbs-phase-progress-list")?.scrollTop ?? 0,
            dialogTop: root?.closest(".rz-dialog-content")?.scrollTop ?? 0
        };
    },
    restoreWbsProgressScroll: function (root, state, trigger, category, phaseId) {
        if (!root?.isConnected || !root.closest(".wbs-progress-dialog")) return;
        const phaseList = root.querySelector(".wbs-phase-progress-list");
        const content = root.closest(".rz-dialog-content");
        if (phaseList) phaseList.scrollTop = state?.phaseTop ?? 0;
        if (content) content.scrollTop = state?.dialogTop ?? 0;
        window.projectLensUi.focusWbsProgressTrigger(root, trigger, category, phaseId);
    },
    focusWbsProgressTrigger: function (root, trigger, category, phaseId) {
        if (!root?.isConnected || !root.classList.contains("wbs-progress-summary")) return;
        const fallback = category
            ? Array.from(root.querySelectorAll("[data-wbs-task-category]")).find(button =>
                button.dataset.wbsTaskCategory === category && button.dataset.wbsProjectPhase === phaseId)
            : root.querySelector(".wbs-progress-details-toggle");
        const candidate = trigger?.isConnected && !trigger.disabled ? trigger : fallback;
        const target = candidate && !candidate.disabled ? candidate : root.querySelector(".wbs-progress-details-toggle:not(:disabled)");
        const disclosure = target?.closest("details");
        if (disclosure && !disclosure.open) disclosure.open = true;
        target?.focus({ preventScroll: true });
    },
    resetWbsProgressTaskScroll: function (root) {
        const items = root?.querySelector(".wbs-progress-task-items");
        if (items) items.scrollTop = 0;
    },
    focusWbsLocateButton: function (root, taskId) {
        if (!root?.isConnected || !root.classList.contains("wbs-progress-task-list")) return;
        root.querySelector(`button[data-wbs-locate-task="${Number(taskId)}"]`)?.focus({ preventScroll: true });
    },
    locateWbsGridTask: async function (gridId, projectId, taskId, phaseId) {
        if (!Number.isInteger(projectId) || !Number.isInteger(taskId) || !Number.isInteger(phaseId)) return false;
        const deadline = Date.now() + 1500;
        let grid, target;
        // Allow the dialog close and newly revealed columns to finish rendering.
        do {
            await new Promise(resolve => setTimeout(resolve, 20));
            grid = document.getElementById(gridId);
            if (!grid?.closest(".task-details-page") || Number(grid.dataset.wbsProjectId) !== projectId) return false;
            target = grid.querySelector(`[data-wbs-locate-task-id="${taskId}"][data-wbs-locate-phase-id="${phaseId}"]`);
            if (!document.querySelector(".wbs-progress-dialog") && target?.getClientRects().length) break;
            target = null;
        } while (Date.now() < deadline);
        if (!target) return false;

        window.projectLensUi.clearWbsLocateHighlight();
        target.scrollIntoView({ behavior: "instant", block: "center", inline: "center" });
        const viewport = target.closest(".rz-data-grid-data");
        const row = target.closest("tr");
        if (viewport && row) {
            const bounds = viewport.getBoundingClientRect();
            let left = bounds.left + 12, right = bounds.right - 12;
            row.querySelectorAll('.rz-frozen-cell-left, .rz-frozen-cell-left-end, .rz-frozen-cell-left-inner')
                .forEach(cell => { left = Math.max(left, cell.getBoundingClientRect().right + 12); });
            row.querySelectorAll('.rz-frozen-cell-right, .rz-frozen-cell-right-end, .rz-frozen-cell-right-inner')
                .forEach(cell => { right = Math.min(right, cell.getBoundingClientRect().left - 12); });
            const top = Math.max(bounds.top, viewport.querySelector("thead")?.getBoundingClientRect().bottom ?? bounds.top) + 12;
            const bottom = bounds.bottom - 12;
            const rect = target.getBoundingClientRect();
            const horizontal = right <= left ? 0 : rect.left < left ? rect.left - left
                : rect.right > right ? Math.min(rect.right - right, rect.left - left) : 0;
            const vertical = bottom <= top ? 0 : rect.top < top ? rect.top - top
                : rect.bottom > bottom ? Math.min(rect.bottom - bottom, rect.top - top) : 0;
            viewport.scrollBy({ left: horizontal, top: vertical, behavior: "instant" });
        }
        target.focus({ preventScroll: true });
        if (document.activeElement !== target || !row) return false;
        row.classList.add("wbs-located-row");
        const dismiss = event => {
            if (event.isTrusted) window.projectLensUi.clearWbsLocateHighlight();
        };
        const events = ["pointerdown", "keydown", "wheel"];
        events.forEach(type => document.addEventListener(type, dismiss, { capture: true, passive: true }));
        window.projectLensUi._clearWbsLocateHighlight = () => {
            events.forEach(type => document.removeEventListener(type, dismiss, true));
            row.classList.remove("wbs-located-row");
        };
        return true;
    },
    clearWbsLocateHighlight: function () {
        window.projectLensUi._clearWbsLocateHighlight?.();
        delete window.projectLensUi._clearWbsLocateHighlight;
    },

    getLocalDate: function () {
        const today = new Date();
        const year = today.getFullYear();
        const month = String(today.getMonth() + 1).padStart(2, "0");
        const day = String(today.getDate()).padStart(2, "0");
        return `${year}-${month}-${day}`;
    },

    downloadExcel: async function (fileName, contentStreamReference) {
        const buffer = await contentStreamReference.arrayBuffer();
        const blob = new Blob([buffer], {
            type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        });
        const url = URL.createObjectURL(blob);
        const anchor = document.createElement("a");
        try {
            anchor.href = url;
            anchor.download = fileName;
            document.body.appendChild(anchor);
            anchor.click();
        } finally {
            anchor.remove();
            URL.revokeObjectURL(url);
        }
    },

    // Register before Radzen opens the panel. Its class mutation is observed in
    // the same browser turn, so final placement happens before the first paint.
    prepareWbsStatusPopup: function (anchor, popupId) {
        const popup = document.getElementById(popupId);
        if (!popup?.classList.contains("wbs-progress-status-popup")) return;
        popup.__wbsPositionObserver?.disconnect();
        popup.removeAttribute("data-wbs-positioned");
        const observer = new MutationObserver(() => {
            if (!popup.classList.contains("rz-open") || popup.classList.contains("rz-close")) return;
            observer.disconnect();
            delete popup.__wbsPositionObserver;
            window.projectLensUi.positionWbsStatusPopup(anchor, popupId);
        });
        popup.__wbsPositionObserver = observer;
        observer.observe(popup, { attributes: true, attributeFilter: ["class"] });
    },

    // Radzen portals these panels to body. Bound them to the visible workspace,
    // excluding its scrollbars, rather than letting them extend beyond main.
    positionWbsStatusPopup: function (anchor, popupId) {
        const popup = document.getElementById(popupId);
        if (!anchor?.isConnected || !popup?.classList.contains("wbs-progress-status-popup") ||
            popup.classList.contains("rz-close") || popup.style.display === "none") return;

        popup.style.position = "fixed";
        const viewport = window.visualViewport;
        const viewportLeft = viewport?.offsetLeft ?? 0;
        const viewportTop = viewport?.offsetTop ?? 0;
        const viewportRight = viewportLeft + (viewport?.width ?? document.documentElement.clientWidth);
        const viewportBottom = viewportTop + (viewport?.height ?? document.documentElement.clientHeight);
        const workspace = anchor.closest("#pl-content > main");
        const bounds = workspace?.getBoundingClientRect();
        const inset = 12;
        const left = Math.max(viewportLeft, bounds ? bounds.left + workspace.clientLeft : viewportLeft) + inset;
        const top = Math.max(viewportTop, bounds ? bounds.top + workspace.clientTop : viewportTop) + inset;
        const right = Math.min(viewportRight, bounds ? bounds.left + workspace.clientLeft + workspace.clientWidth : viewportRight) - inset;
        const bottom = Math.min(viewportBottom, bounds ? bounds.top + workspace.clientTop + workspace.clientHeight : viewportBottom) - inset;
        if (right <= left || bottom <= top) return;

        popup.style.maxWidth = `${right - left}px`;
        popup.style.maxHeight = `${bottom - top}px`;
        // offset sizes ignore entrance animation transforms.
        const width = popup.offsetWidth;
        const height = popup.offsetHeight;
        const target = anchor.getBoundingClientRect();
        const gap = 8;
        const below = bottom - target.bottom - gap;
        const above = target.top - gap - top;
        const preferredTop = below >= height || below >= above
            ? target.bottom + gap : target.top - gap - height;
        popup.style.left = `${Math.max(left, Math.min(target.right - width, right - width))}px`;
        popup.style.top = `${Math.max(top, Math.min(preferredTop, bottom - height))}px`;
        popup.setAttribute("data-wbs-positioned", "true");
    },

    // Date buttons, numeric inputs and dropdowns share the same edit focus path.
    focusWbsEditor: function (editorId) {
        const editor = document.getElementById(editorId);
        if (!editor || !editor.closest(".task-details-page")) return false;
        const controls = editor.querySelectorAll(
            'button.wdp-input, input:not([type="hidden"]), textarea, [role="combobox"][tabindex]');
        const control = Array.from(controls).find(element =>
            element.tabIndex >= 0 && !element.matches(":disabled") &&
            !element.closest('[aria-disabled="true"], .rz-state-disabled') &&
            element.getClientRects().length > 0);
        if (!control) return false;

        // Instant scrolling lets keyboard focus land immediately without a
        // later browser focus-scroll undoing the horizontal grid position.
        editor.scrollIntoView({ behavior: "instant", block: "center", inline: "center" });
        const viewport = editor.closest(".rz-data-grid-data");
        const row = editor.closest("tr");
        if (viewport && row) {
            const bounds = viewport.getBoundingClientRect();
            let left = bounds.left + 12;
            let right = bounds.right - 12;
            // Keep the editor clear of the frozen number and Actions columns.
            row.querySelectorAll('.rz-frozen-cell-left, .rz-frozen-cell-left-end, .rz-frozen-cell-left-inner')
                .forEach(cell => { left = Math.max(left, cell.getBoundingClientRect().right + 12); });
            row.querySelectorAll('.rz-frozen-cell-right, .rz-frozen-cell-right-end, .rz-frozen-cell-right-inner')
                .forEach(cell => { right = Math.min(right, cell.getBoundingClientRect().left - 12); });
            const header = viewport.querySelector("thead");
            const top = Math.max(bounds.top, header?.getBoundingClientRect().bottom ?? bounds.top) + 12;
            const bottom = bounds.bottom - 12;
            const target = control.getBoundingClientRect();
            const horizontal = right <= left ? 0 : target.left < left ? target.left - left
                : target.right > right ? Math.min(target.right - right, target.left - left) : 0;
            const vertical = bottom <= top ? 0 : target.top < top ? target.top - top
                : target.bottom > bottom ? Math.min(target.bottom - bottom, target.top - top) : 0;
            viewport.scrollBy({ left: horizontal, top: vertical, behavior: "instant" });
        }
        control.focus({ preventScroll: true });
        return document.activeElement === control;
    },





    initialize: function () {


        console.log(
            "ProjectLens UI initialized"
        );


        this.enableRipple();


        this.enableKeyboardShortcut();


    },





    /*
        Button ripple animation
    */

    enableRipple: function () {


        document
            .querySelectorAll(
                ".pl-create-btn, .pl-save, .pl-icon-btn"
            )
            .forEach(button => {


                button.addEventListener(
                    "click",
                    function (event) {


                        let ripple =
                            document.createElement("span");


                        ripple.className =
                            "pl-ripple";



                        let rect =
                            button.getBoundingClientRect();



                        ripple.style.left =
                            event.clientX - rect.left + "px";



                        ripple.style.top =
                            event.clientY - rect.top + "px";



                        button.appendChild(ripple);



                        setTimeout(
                            () => {

                                ripple.remove();

                            },
                            600
                        );


                    }
                );


            });


    },







    /*
        Ctrl + N
        Create new project shortcut
    */

    enableKeyboardShortcut: function () {


        document.addEventListener(
            "keydown",
            function (event) {


                if (
                    event.ctrlKey &&
                    event.key.toLowerCase() === "n"
                ) {


                    event.preventDefault();



                    let button =
                        document.querySelector(
                            ".pl-create-btn"
                        );



                    if (button) {

                        button.click();

                    }


                }


            }
        );


    },






    /*
        Focus first input in dialog
    */

    focusDialogInput: function () {


        setTimeout(
            function () {


                let input =
                    document.querySelector(
                        ".pl-form input"
                    );


                if (input) {

                    input.focus();

                }


            },
            300
        );


    },







    /*
        Smooth scroll helper
    */

    scrollToTop: function () {


        window.scrollTo({

            top: 0,

            behavior: "smooth"

        });


    }

};
