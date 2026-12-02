for (const wrapper of document.querySelectorAll<HTMLElement>("[data-password-toggle]")) {
  const inputId = wrapper.dataset.passwordToggle;
  const input = inputId ? document.getElementById(inputId) : null;
  const button = wrapper.querySelector<HTMLButtonElement>("button");
  if (!(input instanceof HTMLInputElement) || !(button instanceof HTMLButtonElement)) continue;

  wrapper.hidden = false;
  button.addEventListener("click", () => {
    const show = input.type === "password";
    input.type = show ? "text" : "password";
    button.setAttribute("aria-pressed", String(show));
    button.textContent = show ? "إخفاء كلمة المرور" : "إظهار كلمة المرور";
    input.focus();
  });
}
