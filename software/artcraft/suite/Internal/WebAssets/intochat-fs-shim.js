(() => {
  if (window.__intochatFsShimInstalled) return;
  window.__intochatFsShimInstalled = true;
  const origClick = HTMLInputElement.prototype.click;
  const pending = new Map();
  let seq = 0;

  HTMLInputElement.prototype.click = function () {
    if (this && this.type === "file" && window.parent && window.parent !== window) {
      const reqId = "fs-" + (++seq);
      pending.set(reqId, this);
      window.parent.postMessage({
        type: "intochat:fs-open",
        reqId,
        accept: this.accept || "",
        multiple: !!this.multiple,
      }, window.location.origin);
      return;
    }
    return origClick.apply(this, arguments);
  };

  if (typeof window.showOpenFilePicker === "function" && window.parent && window.parent !== window) {
    window.showOpenFilePicker = function (options) {
      return new Promise((resolve, reject) => {
        const reqId = "fs-" + (++seq);
        const acceptList = [];
        if (options && Array.isArray(options.types)) {
          for (const t of options.types) {
            if (t && t.accept && typeof t.accept === "object") {
              for (const exts of Object.values(t.accept)) {
                if (Array.isArray(exts)) acceptList.push(...exts);
              }
            }
          }
        }
        pending.set(reqId, { resolve, reject, isPickerApi: true });
        window.parent.postMessage({
          type: "intochat:fs-open",
          reqId,
          accept: acceptList.join(","),
          multiple: !!(options && options.multiple),
        }, window.location.origin);
      });
    };
  }

  window.addEventListener("message", (ev) => {
    if (ev.origin !== window.location.origin || !ev.data || ev.data.type !== "intochat:fs-open-result") return;
    const entry = pending.get(ev.data.reqId);
    pending.delete(ev.data.reqId);
    if (!entry) return;
    if (entry.isPickerApi) {
      if (ev.data.cancelled || !Array.isArray(ev.data.files) || ev.data.files.length === 0) {
        entry.reject(new DOMException("The user aborted a request.", "AbortError"));
        return;
      }
      const handles = ev.data.files.map((f) => ({
        kind: "file",
        name: f.name,
        async getFile() { return new File([f.bytes], f.name, { type: f.mime || "application/octet-stream" }); },
      }));
      entry.resolve(handles);
      return;
    }
    if (ev.data.cancelled || !Array.isArray(ev.data.files) || ev.data.files.length === 0) return;
    const dt = new DataTransfer();
    for (const f of ev.data.files) {
      dt.items.add(new File([f.bytes], f.name, { type: f.mime || "application/octet-stream" }));
    }
    Object.defineProperty(entry, "files", { value: dt.files, configurable: true });
    entry.dispatchEvent(new Event("change", { bubbles: true }));
  });
})();
