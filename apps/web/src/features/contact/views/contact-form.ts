const form = document.querySelector<HTMLFormElement>("[data-contact-form]");
const submit = form?.querySelector<HTMLButtonElement>("[data-contact-submit]");
const submitLabel = form?.querySelector<HTMLElement>("[data-submit-label]");
const statusRegion = form?.querySelector<HTMLElement>("[data-contact-submitting]");
const defaultLabel = submitLabel?.textContent ?? "إرسال الرسالة";

function resetSubmission() {
  if (!form) return;
  delete form.dataset.submitting;
  form.removeAttribute("aria-busy");
  if (submit) submit.disabled = false;
  if (submitLabel) submitLabel.textContent = defaultLabel;
  if (statusRegion) statusRegion.hidden = true;
}

if (form) {
  form.addEventListener("submit", (event) => {
    if (form.dataset.submitting === "true") {
      event.preventDefault();
      return;
    }
    form.dataset.submitting = "true";
    form.setAttribute("aria-busy", "true");
    if (submit) submit.disabled = true;
    if (submitLabel) submitLabel.textContent = "جاري الإرسال...";
    if (statusRegion) statusRegion.hidden = false;
  });
}

window.addEventListener("pageshow", resetSubmission);
