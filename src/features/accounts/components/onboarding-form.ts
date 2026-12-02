for (const form of document.querySelectorAll<HTMLFormElement>("form[data-onboarding-form]")) {
  const panels = [...form.querySelectorAll<HTMLElement>("[data-onboarding-panel]")];
  const progress = form.querySelector<HTMLElement>("[data-onboarding-progress] [role='progressbar']");
  const stepLabel = form.querySelector<HTMLElement>("[data-onboarding-step-label]");
  const controls = form.querySelector<HTMLElement>("[data-onboarding-controls]");
  const previous = form.querySelector<HTMLElement>("[data-onboarding-previous]");
  const next = form.querySelector<HTMLElement>("[data-onboarding-next]");
  const submit = form.querySelector<HTMLElement>("[data-onboarding-submit]");
  if (!panels.length || !controls || !previous || !next || !submit) continue;
  const submitControl = submit;

  const showAll = form.dataset.showAllSteps === "true";
  let currentStep = showAll ? panels.length - 1 : 0;

  function hasSelection(panel: HTMLElement): boolean {
    return Boolean(panel.querySelector<HTMLInputElement>("input[type='checkbox']:checked"));
  }

  function setClientError(panel: HTMLElement, visible: boolean): void {
    const message = panel.querySelector<HTMLElement>("[data-onboarding-client-error]");
    if (message) message.hidden = !visible;
    panel.setAttribute("aria-invalid", String(visible || panel.dataset.serverInvalid === "true"));
  }

  for (const panel of panels) {
    panel.dataset.serverInvalid = panel.getAttribute("aria-invalid") === "true" ? "true" : "false";
  }

  function validateStep(step: number): boolean {
    const panel = panels[step];
    if (!panel || step > 1) return true;
    const valid = hasSelection(panel);
    setClientError(panel, !valid);
    if (!valid) panel.querySelector<HTMLInputElement>("input[type='checkbox']")?.focus();
    return valid;
  }

  function renderStep(focus = false): void {
    panels.forEach((panel, index) => {
      panel.hidden = !showAll && index !== currentStep;
    });
    if (previous) previous.hidden = currentStep === 0;
    if (next) next.hidden = currentStep === panels.length - 1;
    submitControl.hidden = !showAll && currentStep !== panels.length - 1;
    if (progress) {
      progress.setAttribute("aria-valuemax", String(panels.length));
      progress.setAttribute("aria-valuenow", String(currentStep + 1));
      progress.style.setProperty("--progress-value", `${Math.round(((currentStep + 1) / panels.length) * 100)}%`);
    }
    if (stepLabel) {
      stepLabel.textContent = showAll
        ? "راجع اختياراتك ثم احفظ المسار"
        : `الخطوة ${currentStep + 1} من ${panels.length}`;
    }
    if (focus) panels[currentStep]?.focus();
  }

  controls.hidden = false;
  previous.querySelector("button")?.addEventListener("click", () => {
    currentStep = Math.max(0, currentStep - 1);
    renderStep(true);
  });
  next.querySelector("button")?.addEventListener("click", () => {
    if (!validateStep(currentStep)) return;
    currentStep = Math.min(panels.length - 1, currentStep + 1);
    renderStep(true);
  });
  form.addEventListener("submit", (event) => {
    const platformsValid = validateStep(0);
    const interestsValid = validateStep(1);
    if (!platformsValid || !interestsValid) {
      event.preventDefault();
      if (!platformsValid) currentStep = 0;
      else if (!interestsValid) currentStep = 1;
      renderStep(true);
    }
  });
  renderStep();
}
