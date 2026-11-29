for (const selector of document.querySelectorAll<HTMLElement>("[data-platform-selector]")) {
  const buttons = Array.from(
    selector.querySelectorAll<HTMLButtonElement>("button[data-platform-option]"),
  );
  const apply = (code: string) => {
    if (!buttons.some((button) => button.dataset.platformOption === code)) return;
    document.documentElement.dataset.platform = code;
    buttons.forEach((button) => {
      button.setAttribute("aria-pressed", String(button.dataset.platformOption === code));
    });
  };
  buttons.forEach((button) => {
    button.addEventListener("click", () => {
      const code = button.dataset.platformOption;
      if (code) apply(code);
    });
  });
  const initial = buttons.find((button) => button.getAttribute("aria-pressed") === "true");
  if (initial?.dataset.platformOption) apply(initial.dataset.platformOption);
}
