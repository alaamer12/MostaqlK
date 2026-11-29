const firstSummary = document.querySelector<HTMLElement>(".app-alert[role='alert'][tabindex='-1']");
const invalidField = document.querySelector<HTMLElement>("[aria-invalid='true']");
if (firstSummary && !invalidField) firstSummary.focus();
