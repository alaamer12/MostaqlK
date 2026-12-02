const offlinePanel = document.querySelector<HTMLElement>("[data-offline-panel]");
const onlinePanel = document.querySelector<HTMLElement>("[data-online-panel]");

if (offlinePanel && onlinePanel) {
  const renderConnection = () => {
    const online = navigator.onLine;
    offlinePanel.hidden = online;
    onlinePanel.hidden = !online;
  };

  renderConnection();
  window.addEventListener("online", renderConnection);
  window.addEventListener("offline", renderConnection);
}
