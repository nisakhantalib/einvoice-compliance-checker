// Small, optional behaviour. Every page works without it.
(function () {
  "use strict";

  var zone = document.querySelector("[data-dropzone]");
  if (!zone) return;

  var input = zone.querySelector('input[type="file"]');
  var picked = zone.querySelector("[data-picked]");

  function show() {
    if (!picked) return;
    var file = input.files && input.files[0];
    picked.textContent = file ? file.name + " (" + Math.max(1, Math.round(file.size / 1024)) + " KB)" : "";
  }

  input.addEventListener("change", show);

  ["dragenter", "dragover"].forEach(function (name) {
    zone.addEventListener(name, function (event) {
      event.preventDefault();
      zone.classList.add("is-over");
    });
  });

  ["dragleave", "drop"].forEach(function (name) {
    zone.addEventListener(name, function (event) {
      event.preventDefault();
      zone.classList.remove("is-over");
    });
  });

  zone.addEventListener("drop", function (event) {
    if (event.dataTransfer && event.dataTransfer.files.length > 0) {
      input.files = event.dataTransfer.files;
      show();
    }
  });
})();
