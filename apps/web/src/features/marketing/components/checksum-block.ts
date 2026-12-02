for (const button of document.querySelectorAll<HTMLButtonElement>("[data-copy-checksum]")) {
  button.classList.remove("app-copy-action--pending");
  button.removeAttribute("aria-hidden");
  button.removeAttribute("tabindex");
  button.addEventListener("click", async () => {
    const status = button.parentElement?.querySelector<HTMLElement>("[data-checksum-status]");
    const checksum = button.dataset.copyChecksum;
    if (!checksum) return;
    if (!navigator.clipboard) {
      if (status) status.textContent = "النسخ التلقائي غير متاح هنا؛ حدّد البصمة وانسخها يدوياً.";
      return;
    }
    try {
      await navigator.clipboard.writeText(checksum);
      if (status) status.textContent = "تم نسخ بصمة SHA-256.";
    } catch {
      if (status) status.textContent = "تعذّر النسخ التلقائي؛ حدّد البصمة وانسخها يدوياً.";
    }
  });
}
