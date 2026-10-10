/* ============================================
   ProjectLens UI Helpers
   Nike / Linear Inspired Interactions
============================================ */


window.projectLensUi = {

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

    // Radzen dates/numbers wrap their input; dropdowns focus their combobox.
    focusWbsEditor: function (editorId) {
        const editor = document.getElementById(editorId);
        if (!editor || !editor.closest(".task-details-page")) return false;
        const controls = editor.querySelectorAll(
            'input:not([type="hidden"]), textarea, [role="combobox"][tabindex]');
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
