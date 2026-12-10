(() => {
    function showInvitationNotice() {
        const dialog = document.querySelector("dialog[data-invitation-notice][open]");
        if (!dialog || dialog.matches(":modal")) return;

        dialog.addEventListener("close", () => {
            document.getElementById("invitation-button")?.focus();
        }, { once: true });
        dialog.removeAttribute("open");
        dialog.showModal();
    }

    window.Blazor?.addEventListener("enhancedload", showInvitationNotice);
    showInvitationNotice();
})();
