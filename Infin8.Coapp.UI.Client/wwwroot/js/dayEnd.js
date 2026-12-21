export function confirmClose(message) {
    return new Promise(resolve => {
        const dialog = document.createElement("dialog");
        dialog.style.cssText = "width:min(32rem,92vw);border:0;border-radius:.75rem;padding:1.5rem";
        dialog.setAttribute("aria-labelledby", "day-end-title");
        dialog.setAttribute("aria-describedby", "day-end-prompt");
        dialog.innerHTML = `<h2 id="day-end-title" class="h5">Confirm Day End</h2>
            <p id="day-end-prompt" style="white-space:pre-line"></p>
            <form method="dialog" class="d-flex justify-content-end gap-2">
                <button autofocus class="btn btn-outline-secondary" value="cancel">Cancel</button>
                <button class="btn btn-primary" value="continue">Continue</button>
            </form>`;
        dialog.querySelector("p").textContent = message;
        dialog.onclose = () => {
            dialog.remove();
            resolve(dialog.returnValue === "continue");
        };
        dialog.onclick = event => { if (event.target === dialog) dialog.close("cancel"); };
        document.body.append(dialog);
        dialog.showModal();
    });
}
