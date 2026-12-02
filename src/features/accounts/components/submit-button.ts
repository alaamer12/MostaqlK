const submittingLabel = "جارٍ الإرسال…";

function restoreSubmitButtons(): void {
  for (const form of document.querySelectorAll<HTMLFormElement>("form[data-native-form]")) {
    const button = form.querySelector<HTMLButtonElement>("[data-submit-control] button");
    const label = form.querySelector<HTMLElement>("[data-submit-label]");
    const status = form.querySelector<HTMLElement>("[data-submit-status]");
    if (button) button.disabled = false;
    if (label?.dataset.restLabel) label.textContent = label.dataset.restLabel;
    if (status) status.textContent = "";
  }
}

for (const form of document.querySelectorAll<HTMLFormElement>("form[data-native-form]")) {
  form.addEventListener("submit", (event) => {
    const button = form.querySelector<HTMLButtonElement>("[data-submit-control] button");
    const label = form.querySelector<HTMLElement>("[data-submit-label]");
    const status = form.querySelector<HTMLElement>("[data-submit-status]");
    if (!(button instanceof HTMLButtonElement) || !label || !status) return;

    label.dataset.restLabel = label.textContent?.trim() ?? "";
    queueMicrotask(() => {
      if (event.defaultPrevented) return;
      button.disabled = true;
      label.textContent = submittingLabel;
      status.textContent = submittingLabel;
    });
  });
}

window.addEventListener("pageshow", restoreSubmitButtons);
