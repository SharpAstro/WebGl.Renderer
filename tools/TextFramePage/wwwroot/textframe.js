// What TextFrame.razor.cs needs from the browser.
(function () {
  let hidden = false;

  window.textFrame = {
    // Resolves inside the next animation frame's callback, so what follows the await runs in that frame.
    nextFrame: () => new Promise(resolve => requestAnimationFrame(() => resolve(performance.now()))),

    // A hidden tab gets no animation frames, so a gap measured across one says nothing.
    watchVisibility: () => {
      hidden = document.hidden;
      document.addEventListener("visibilitychange", () => { hidden = hidden || document.hidden; });
    },
    wasHidden: () => hidden,

    dataUrl: id => document.getElementById(id).toDataURL(),
  };
})();
