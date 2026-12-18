(function () {
  "use strict";

  const MEDIA_EXT = new Set([
    ".mp4", ".m4v", ".mkv", ".webm", ".mov", ".avi", ".ts", ".m2ts",
    ".mp3", ".flac", ".wav", ".ogg", ".oga", ".opus", ".m4a", ".aac",
    ".png", ".jpg", ".jpeg", ".gif", ".webp"
  ]);

  function extOf(name) {
    const dot = String(name || "").lastIndexOf(".");
    return dot >= 0 ? String(name).slice(dot).toLowerCase() : "";
  }

  function kindOf(name, mime) {
    const ext = extOf(name);
    if ([".png", ".jpg", ".jpeg", ".gif", ".webp"].includes(ext) || (mime && mime.startsWith("image/"))) return "Picture";
    if ([".mp3", ".flac", ".wav", ".ogg", ".oga", ".opus", ".m4a", ".aac"].includes(ext) || (mime && mime.startsWith("audio/"))) return "Music";
    return "Video";
  }

  function isMediaFile(name, mime) {
    return MEDIA_EXT.has(extOf(name)) || (mime && (mime.startsWith("video/") || mime.startsWith("audio/") || mime.startsWith("image/")));
  }

  function formatClock(seconds) {
    const s = Math.max(0, Math.floor(Number(seconds) || 0));
    const h = Math.floor(s / 3600);
    const m = Math.floor((s % 3600) / 60);
    const rem = s % 60;
    const pad = (n) => (n < 10 ? "0" + n : String(n));
    return h > 0 ? h + ":" + pad(m) + ":" + pad(rem) : m + ":" + pad(rem);
  }

  function stripTokenFromUrl(href) {
    const url = new URL(href, "http://localhost");
    const token = url.searchParams.get("token");
    if (token) {
      url.searchParams.delete("token");
    }
    return { token, cleanPath: url.pathname + url.search + url.hash };
  }

  function buildFolderManifest(deviceId, deviceName, folders) {
    return {
      deviceId: deviceId || "phone-web",
      deviceName: deviceName || "Phone",
      folders: (folders || []).map((f) => ({
        id: f.id,
        name: f.name,
        shared: Boolean(f.shared),
        files: (f.files || []).map((file) => ({
          id: file.id,
          name: file.name,
          kind: file.kind,
          sizeBytes: file.sizeBytes || 0,
          mimeType: file.mimeType || null,
          uploadedItemId: file.uploadedItemId || null
        }))
      }))
    };
  }

  function createController(deps) {
    const fetchFn = deps.fetch || globalThis.fetch.bind(globalThis);
    const store = {
      token: deps.initialToken || null,
      deviceId: deps.deviceId || "phone-web",
      deviceName: deps.deviceName || "Phone",
      state: null,
      localPlayMode: false,
      libraryView: "All",
      libraryDevice: "",
      libraryFolder: "",
      libraryQuery: "",
      phoneFolders: []
    };

    async function apiFetch(path, options) {
      const opts = Object.assign({}, options || {});
      const headers = Object.assign({}, opts.headers || {});
      if (store.token && !headers["X-Rex-Token"]) {
        headers["X-Rex-Token"] = store.token;
      }
      opts.headers = headers;
      opts.credentials = "same-origin";
      return fetchFn(path, opts);
    }

    async function pairWithPin(pin, deviceName) {
      const res = await apiFetch("/api/v1/pair", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ pin: String(pin || "").trim(), deviceName: deviceName || "Phone", deviceKind: "phone" })
      });
      const data = await res.json();
      if (!res.ok) {
        throw new Error(data.error || "Pairing failed.");
      }
      store.token = data.token;
      store.deviceId = data.deviceId;
      store.deviceName = data.deviceName;
      return data;
    }

    async function sendCommand(cmd) {
      const res = await apiFetch("/api/v1/command", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(cmd)
      });
      if (!res.ok) {
        const data = await res.json().catch(() => ({}));
        throw new Error(data.error || "Command failed.");
      }
      return res.json();
    }

    async function syncPhoneFolders() {
      const manifest = buildFolderManifest(store.deviceId, store.deviceName, store.phoneFolders);
      const res = await apiFetch("/api/v1/devices/folders", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(manifest)
      });
      return res.ok;
    }

    async function uploadPhoneFile(folder, entry, playOn) {
      const res = await apiFetch("/api/v1/phone/upload", {
        method: "POST",
        headers: {
          "Content-Type": "application/octet-stream",
          "X-Rex-Filename": encodeURIComponent(entry.name),
          "X-Rex-Folder-Id": folder.id,
          "X-Rex-Folder-Name": encodeURIComponent(folder.name),
          "X-Rex-Device-Id": store.deviceId,
          "X-Rex-Play-On": playOn || "none"
        },
        body: entry.file
      });
      const data = await res.json();
      if (!res.ok) {
        throw new Error(data.error || "Upload failed.");
      }
      entry.uploadedItemId = data.itemId;
      await syncPhoneFolders();
      return data;
    }

    return {
      store,
      apiFetch,
      pairWithPin,
      sendCommand,
      syncPhoneFolders,
      uploadPhoneFile
    };
  }

  function startBrowserUi() {
    if (typeof document === "undefined" || !document.getElementById("tabs")) return;
    const { token, cleanPath } = stripTokenFromUrl(globalThis.location.href);
    if (token && globalThis.history && globalThis.history.replaceState) {
      globalThis.history.replaceState(null, "", cleanPath);
    }

    const ctrl = createController({ initialToken: token });
    const $ = (id) => document.getElementById(id);
    const pinOverlay = $("pin-overlay");
    const netBanner = $("net-banner");
    const connStatus = $("conn-status");
    const phoneVideo = $("phone-video");
    const phoneAudio = $("phone-audio");
    const phoneWrap = $("phone-player-wrap");
    let eventSource = null;
    let folderCounter = 1;
    let activePhonePlayUrl = null;
    let activeLocalBlobUrl = null;

    function switchTab(tabName) {
      document.body.dataset.tab = tabName;
      document.querySelectorAll(".tab").forEach((btn) => {
        const active = btn.dataset.tab === tabName;
        btn.classList.toggle("active", active);
        btn.setAttribute("aria-selected", String(active));
      });
      document.querySelectorAll(".tab-panel").forEach((panel) => {
        panel.hidden = panel.id !== "tab-" + tabName;
      });
      if (tabName === "library") refreshLibrary();
      if (tabName === "devices") renderDevices();
    }

    $("tabs").addEventListener("click", (e) => {
      const btn = e.target.closest(".tab");
      if (btn) switchTab(btn.dataset.tab);
    });

    function renderState(state) {
      ctrl.store.state = state;
      $("host-badge").textContent = state.hostName || "LAN";
      $("output-pill").textContent = state.outputTarget === "both" ? "PC + TV"
        : state.outputTarget && state.outputTarget.startsWith("tv:") ? "Fire TV" : "Desktop";
      const pb = state.playback || {};
      $("now-title").textContent = pb.title || "Nothing playing";
      $("now-artist").textContent = pb.artist || pb.state || "Idle";
      const lyric = $("now-lyric");
      if (pb.activeLyricLine) {
        lyric.textContent = pb.activeLyricLine;
        lyric.hidden = false;
      } else {
        lyric.hidden = true;
      }
      const art = $("now-art");
      if (pb.artworkUrl) {
        art.src = pb.artworkUrl;
        art.hidden = false;
      } else {
        art.hidden = true;
      }

      $("btn-play").textContent = pb.state === "Playing" || pb.state === "Buffering" ? "Pause" : "Play";
      $("btn-shuffle").setAttribute("aria-pressed", String(Boolean(pb.shuffle)));
      $("btn-shuffle").classList.toggle("lit", Boolean(pb.shuffle));
      $("btn-repeat").textContent = "Repeat: " + (pb.repeat || "Off");
      $("btn-repeat").classList.toggle("lit", pb.repeat && pb.repeat !== "Off");
      $("btn-speed").textContent = (pb.speed || 1) + "x";
      $("btn-mute").classList.toggle("lit", Boolean(pb.muted));
      $("btn-subtitles").classList.toggle("lit", Boolean(state.subtitlesEnabled));
      $("volume-bar").value = String(pb.volume ?? 1);
      $("seek-bar").max = String(Math.max(1, pb.durationSeconds || 100));
      if (!ctrl.store.localPlayMode) {
        $("seek-bar").value = String(pb.positionSeconds || 0);
        $("time-elapsed").textContent = formatClock(pb.positionSeconds || 0);
        $("time-duration").textContent = formatClock(pb.durationSeconds || 0);
      }

      renderOutputTargets(state);
      renderQueue(state.queue || []);
      renderDevices();
    }

    function renderOutputTargets(state) {
      const host = $("output-targets");
      host.replaceChildren();
      const addTarget = (label, value) => {
        const b = document.createElement("button");
        b.className = "chip" + ((ctrl.store.localPlayMode && value === "phone") || (!ctrl.store.localPlayMode && state.outputTarget === value) ? " lit" : "");
        b.textContent = label;
        b.addEventListener("click", () => {
          if (value === "phone") {
            ctrl.store.localPlayMode = true;
            if (state.playback && state.playback.streamUrl) {
              playUrlOnPhone(state.playback.streamUrl, state.playback.kind, state.playback.title, state.playback.subtitleUrl);
            }
          } else {
            ctrl.store.localPlayMode = false;
            phoneVideo.pause();
            phoneAudio.pause();
            phoneWrap.hidden = true;
            ctrl.sendCommand({ action: "set-output", outputTarget: value }).catch(() => {});
          }
          renderOutputTargets(state);
        });
        host.appendChild(b);
      };
      addTarget("This Phone", "phone");
      addTarget("Desktop", "desktop");
      const tvs = (state.connectedDevices || []).filter((d) => d.kind === "tv");
      tvs.forEach((tv) => {
        addTarget(tv.name, "tv:" + tv.id);
      });
      if (tvs.length > 0) addTarget("Desktop + TV", "both");
    }

    function playUrlOnPhone(streamUrl, kind, title, subtitleUrl) {
      ctrl.store.localPlayMode = true;
      if (activeLocalBlobUrl) {
        URL.revokeObjectURL(activeLocalBlobUrl);
        activeLocalBlobUrl = null;
      }
      phoneWrap.hidden = false;
      $("phone-player-label").textContent = "Playing on this phone: " + (title || "Media");
      activePhonePlayUrl = streamUrl;
      if (kind === "Music") {
        phoneVideo.hidden = true;
        phoneVideo.pause();
        phoneAudio.hidden = false;
        phoneAudio.src = streamUrl;
        phoneAudio.play().catch(() => {});
      } else {
        phoneAudio.hidden = true;
        phoneAudio.pause();
        phoneVideo.hidden = false;
        phoneVideo.replaceChildren();
        phoneVideo.src = streamUrl;
        if (subtitleUrl) {
          const track = document.createElement("track");
          track.kind = "subtitles";
          track.label = "Subtitles";
          track.srclang = "en";
          track.src = subtitleUrl;
          track.default = true;
          phoneVideo.appendChild(track);
        }
        phoneVideo.play().catch(() => {});
      }
    }

    function renderQueue(queue) {
      const host = $("queue-list");
      host.replaceChildren();
      $("queue-count").textContent = String(queue.length);
      $("queue-empty").hidden = queue.length > 0;
      queue.forEach((item) => {
        const row = document.createElement("div");
        row.className = "item-row";
        const info = document.createElement("div");
        info.className = "item-info";
        const t = document.createElement("div");
        t.className = "item-title";
        t.textContent = (item.isCurrent ? "> " : "") + item.title;
        const s = document.createElement("div");
        s.className = "item-sub";
        s.textContent = [item.artist, item.sourceDevice].filter(Boolean).join(" · ");
        info.append(t, s);
        const btn = document.createElement("button");
        btn.className = "chip";
        btn.textContent = "Play";
        btn.addEventListener("click", () => ctrl.sendCommand({ action: "play-queue-index", queueIndex: item.index }));
        row.append(info, btn);
        host.appendChild(row);
      });
    }

    async function refreshLibrary() {
      const params = new URLSearchParams();
      if (ctrl.store.libraryView) params.set("view", ctrl.store.libraryView);
      if (ctrl.store.libraryDevice) params.set("device", ctrl.store.libraryDevice);
      if (ctrl.store.libraryFolder) params.set("folder", ctrl.store.libraryFolder);
      if (ctrl.store.libraryQuery) params.set("q", ctrl.store.libraryQuery);
      const res = await ctrl.apiFetch("/api/v1/library?" + params.toString());
      if (res.status === 401) {
        pinOverlay.hidden = false;
        return;
      }
      const data = await res.json();
      renderLibraryFilters(data.folders || []);
      renderLibraryItems(data.items || []);
    }

    function renderLibraryFilters(folders) {
      const devHost = $("lib-devices");
      devHost.replaceChildren();
      const devs = new Map([["", "All devices"]]);
      folders.forEach((f) => devs.set(f.deviceId, f.deviceName));
      devs.forEach((label, id) => {
        const b = document.createElement("button");
        b.className = "chip" + (ctrl.store.libraryDevice === id ? " lit" : "");
        b.textContent = label;
        b.addEventListener("click", () => {
          ctrl.store.libraryDevice = id;
          ctrl.store.libraryFolder = "";
          refreshLibrary();
        });
        devHost.appendChild(b);
      });

      const folHost = $("lib-folders");
      folHost.replaceChildren();
      const allBtn = document.createElement("button");
      allBtn.className = "chip" + (ctrl.store.libraryFolder === "" ? " lit" : "");
      allBtn.textContent = "All folders";
      allBtn.addEventListener("click", () => {
        ctrl.store.libraryFolder = "";
        refreshLibrary();
      });
      folHost.appendChild(allBtn);
      folders.filter((f) => !ctrl.store.libraryDevice || f.deviceId === ctrl.store.libraryDevice).forEach((f) => {
        const b = document.createElement("button");
        b.className = "chip" + (ctrl.store.libraryFolder === f.id ? " lit" : "");
        b.textContent = f.name + " (" + f.itemCount + ")";
        b.addEventListener("click", () => {
          ctrl.store.libraryFolder = f.id;
          refreshLibrary();
        });
        folHost.appendChild(b);
      });
    }

    function renderLibraryItems(items) {
      const host = $("lib-items");
      host.replaceChildren();
      $("lib-empty").hidden = items.length > 0;
      items.forEach((item) => {
        const row = document.createElement("div");
        row.className = "item-row";
        const info = document.createElement("div");
        info.className = "item-info";
        const t = document.createElement("div");
        t.className = "item-title";
        t.textContent = item.title;
        const s = document.createElement("div");
        s.className = "item-sub";
        s.textContent = [item.subtitle, item.deviceName, item.durationSeconds ? formatClock(item.durationSeconds) : null].filter(Boolean).join(" · ");
        info.append(t, s);

        const acts = document.createElement("div");
        acts.className = "item-actions";
        const bPhone = document.createElement("button");
        bPhone.className = "chip";
        bPhone.textContent = "Phone";
        bPhone.addEventListener("click", () => {
          switchTab("remote");
          playUrlOnPhone(item.streamUrl, item.kind, item.title, item.subtitleUrl);
        });
        const bDesk = document.createElement("button");
        bDesk.className = "chip";
        bDesk.textContent = "PC";
        bDesk.addEventListener("click", () => ctrl.sendCommand({ action: "play-item", itemId: item.itemId, outputTarget: "desktop" }));
        const bTv = document.createElement("button");
        bTv.className = "chip";
        bTv.textContent = "TV";
        bTv.addEventListener("click", () => ctrl.sendCommand({ action: "play-item", itemId: item.itemId, outputTarget: "tv" }));
        const bQ = document.createElement("button");
        bQ.className = "chip";
        bQ.textContent = "+Queue";
        bQ.addEventListener("click", () => ctrl.sendCommand({ action: "enqueue-item", itemId: item.itemId }));
        acts.append(bPhone, bDesk, bTv, bQ);

        row.append(info, acts);
        host.appendChild(row);
      });
    }

    async function readFilesFromDirectoryHandle(dirHandle) {
      const files = [];
      for await (const [, entry] of dirHandle.entries()) {
        if (entry.kind === "file") {
          const file = await entry.getFile();
          if (isMediaFile(file.name, file.type)) {
            files.push({
              id: entry.name + "-" + file.size,
              name: file.name,
              kind: kindOf(file.name, file.type),
              sizeBytes: file.size,
              mimeType: file.type,
              file
            });
          }
        }
      }
      return files;
    }

    function renderPhoneFolders() {
      const host = $("phone-folders-list");
      host.replaceChildren();
      $("phone-folders-empty").hidden = ctrl.store.phoneFolders.length > 0;
      ctrl.store.phoneFolders.forEach((folder) => {
        const card = document.createElement("div");
        card.className = "folder-card";
        const head = document.createElement("div");
        head.className = "folder-head";
        const title = document.createElement("strong");
        title.textContent = folder.name + " (" + folder.files.length + " files)";
        const headBtns = document.createElement("div");
        headBtns.className = "item-actions";

        if (folder.handle) {
          const rescan = document.createElement("button");
          rescan.className = "chip";
          rescan.textContent = "Rescan";
          rescan.addEventListener("click", async () => {
            folder.files = await readFilesFromDirectoryHandle(folder.handle);
            renderPhoneFolders();
            if (folder.shared) await ctrl.syncPhoneFolders();
          });
          headBtns.appendChild(rescan);
        }

        const shareBtn = document.createElement("button");
        shareBtn.className = "chip" + (folder.shared ? " lit" : "");
        shareBtn.textContent = folder.shared ? "Shared" : "Share with room";
        shareBtn.addEventListener("click", async () => {
          folder.shared = !folder.shared;
          renderPhoneFolders();
          await ctrl.syncPhoneFolders();
          if (folder.shared) {
            const st = $("folder-upload-status");
            st.hidden = false;
            st.textContent = "Uploading shared files from " + folder.name + "...";
            for (const f of folder.files) {
              if (!f.uploadedItemId) {
                await ctrl.uploadPhoneFile(folder, f, "none");
              }
            }
            st.textContent = "Shared " + folder.name + " with Desktop and Fire TV.";
          }
        });
        headBtns.appendChild(shareBtn);
        head.append(title, headBtns);
        card.appendChild(head);

        folder.files.forEach((entry) => {
          const row = document.createElement("div");
          row.className = "item-row";
          const info = document.createElement("div");
          info.className = "item-info";
          const n = document.createElement("div");
          n.className = "item-title";
          n.textContent = entry.name;
          const s = document.createElement("div");
          s.className = "item-sub";
          s.textContent = entry.kind + " · " + Math.max(1, Math.round(entry.sizeBytes / 1024)) + " KB" + (entry.uploadedItemId ? " · Synced" : "");
          info.append(n, s);

          const acts = document.createElement("div");
          acts.className = "item-actions";
          const playLocal = document.createElement("button");
          playLocal.className = "chip";
          playLocal.textContent = "Play here";
          playLocal.addEventListener("click", () => {
            switchTab("remote");
            const blobUrl = URL.createObjectURL(entry.file);
            playUrlOnPhone(blobUrl, entry.kind, entry.name, null);
            activeLocalBlobUrl = blobUrl;
          });
          const sendTv = document.createElement("button");
          sendTv.className = "chip";
          sendTv.textContent = "Play on TV";
          sendTv.addEventListener("click", async () => {
            const st = $("folder-upload-status");
            st.hidden = false;
            st.textContent = "Sending " + entry.name + " to TV...";
            await ctrl.uploadPhoneFile(folder, entry, "tv");
            st.textContent = "Playing " + entry.name + " on TV.";
            renderPhoneFolders();
          });
          const sendPc = document.createElement("button");
          sendPc.className = "chip";
          sendPc.textContent = "PC";
          sendPc.addEventListener("click", async () => {
            const st = $("folder-upload-status");
            st.hidden = false;
            st.textContent = "Sending " + entry.name + " to Desktop...";
            await ctrl.uploadPhoneFile(folder, entry, "desktop");
            st.textContent = "Playing " + entry.name + " on Desktop.";
            renderPhoneFolders();
          });
          acts.append(playLocal, sendTv, sendPc);
          row.append(info, acts);
          card.appendChild(row);
        });
        host.appendChild(card);
      });
    }

    function renderDevices() {
      const host = $("devices-list");
      host.replaceChildren();
      const state = ctrl.store.state;
      if (!state) return;
      const pcRow = document.createElement("div");
      pcRow.className = "item-row";
      pcRow.innerHTML = "<div class='item-info'><div class='item-title'></div><div class='item-sub'>Host desktop player</div></div>";
      pcRow.querySelector(".item-title").textContent = state.hostName || "Desktop";
      host.appendChild(pcRow);
      (state.connectedDevices || []).forEach((d) => {
        const row = document.createElement("div");
        row.className = "item-row";
        const info = document.createElement("div");
        info.className = "item-info";
        const t = document.createElement("div");
        t.className = "item-title";
        t.textContent = d.name + " (" + d.kind.toUpperCase() + ")";
        const s = document.createElement("div");
        s.className = "item-sub";
        s.textContent = (d.online ? "Online" : "Paired") + " · " + (d.sharedFolderCount || 0) + " shared folder(s)";
        info.append(t, s);
        row.appendChild(info);
        host.appendChild(row);
      });
    }

    function connectEvents() {
      if (eventSource) eventSource.close();
      eventSource = new EventSource("/api/v1/events");
      eventSource.addEventListener("state", (e) => {
        pinOverlay.hidden = true;
        netBanner.hidden = true;
        connStatus.textContent = "connected";
        renderState(JSON.parse(e.data));
      });
      eventSource.addEventListener("ping", () => {
        netBanner.hidden = true;
        connStatus.textContent = "connected";
      });
      eventSource.addEventListener("bye", () => {
        eventSource.close();
        pinOverlay.hidden = false;
        connStatus.textContent = "disconnected";
      });
      eventSource.onerror = () => {
        netBanner.hidden = false;
        connStatus.textContent = "reconnecting...";
      };
    }

    async function boot() {
      const res = await ctrl.apiFetch("/api/v1/state");
      if (res.status === 401) {
        pinOverlay.hidden = false;
        connStatus.textContent = "pairing required";
        return;
      }
      if (res.ok) {
        pinOverlay.hidden = true;
        renderState(await res.json());
        connectEvents();
      }
    }

    $("pin-submit").addEventListener("click", async () => {
      $("pin-error").textContent = "";
      try {
        await ctrl.pairWithPin($("pin-input").value, $("device-name-input").value);
        pinOverlay.hidden = true;
        await boot();
      } catch (err) {
        $("pin-error").textContent = err.message;
      }
    });

    $("btn-play").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "play-pause" }));
    $("btn-prev").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "previous" }));
    $("btn-next").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "next" }));
    $("btn-stop").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "stop" }));
    $("btn-back10").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "jump-back-short" }));
    $("btn-fwd10").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "jump-forward-short" }));
    $("btn-mute").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "mute" }));
    $("btn-shuffle").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "toggle-shuffle" }));
    $("btn-repeat").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "cycle-repeat" }));
    $("btn-subtitles").addEventListener("click", () => ctrl.sendCommand({ action: "command", commandId: "toggle-subtitles" }));
    $("btn-speed").addEventListener("click", () => {
      const cur = (ctrl.store.state && ctrl.store.state.playback && ctrl.store.state.playback.speed) || 1;
      const steps = [0.5, 1, 1.25, 1.5, 2];
      const next = steps[(steps.indexOf(cur) + 1) % steps.length];
      ctrl.sendCommand({ action: "set-speed", speed: next });
    });
    $("seek-bar").addEventListener("change", (e) => ctrl.sendCommand({ action: "seek", positionSeconds: Number(e.target.value) }));
    $("volume-bar").addEventListener("input", (e) => ctrl.sendCommand({ action: "set-volume", volume: Number(e.target.value) }));

    $("lib-views").addEventListener("click", (e) => {
      const b = e.target.closest("[data-view]");
      if (!b) return;
      ctrl.store.libraryView = b.dataset.view;
      $("lib-views").querySelectorAll(".chip").forEach((c) => c.classList.toggle("lit", c === b));
      ctrl.sendCommand({ action: "navigate-library", surface: "library", libraryView: b.dataset.view }).catch(() => {});
      refreshLibrary();
    });
    $("lib-search").addEventListener("input", (e) => {
      ctrl.store.libraryQuery = e.target.value;
      refreshLibrary();
    });
    $("lib-refresh").addEventListener("click", refreshLibrary);

    $("btn-add-folder").addEventListener("click", async () => {
      if (globalThis.showDirectoryPicker) {
        try {
          const handle = await globalThis.showDirectoryPicker();
          const files = await readFilesFromDirectoryHandle(handle);
          ctrl.store.phoneFolders.push({ id: "pf-" + folderCounter++, name: handle.name, handle, shared: false, files });
          renderPhoneFolders();
          return;
        } catch (err) {
          if (err && err.name === "AbortError") return;
        }
      }
      $("fallback-dir-input").click();
    });

    $("btn-add-files").addEventListener("click", () => $("fallback-files-input").click());

    function ingestFileList(fileList, defaultName) {
      const items = Array.from(fileList || []).filter((f) => isMediaFile(f.name, f.type));
      if (items.length === 0) return;
      const firstRel = items[0].webkitRelativePath || "";
      const name = firstRel.includes("/") ? firstRel.split("/")[0] : defaultName;
      ctrl.store.phoneFolders.push({
        id: "pf-" + folderCounter++,
        name,
        shared: false,
        files: items.map((file, idx) => ({
          id: file.name + "-" + idx + "-" + file.size,
          name: file.name,
          kind: kindOf(file.name, file.type),
          sizeBytes: file.size,
          mimeType: file.type,
          file
        }))
      });
      renderPhoneFolders();
    }

    $("fallback-dir-input").addEventListener("change", (e) => ingestFileList(e.target.files, "Phone Folder"));
    $("fallback-files-input").addEventListener("change", (e) => ingestFileList(e.target.files, "Selected Files"));

    void activePhonePlayUrl;
    boot();
  }

  globalThis.__RexRemote = {
    extOf,
    kindOf,
    isMediaFile,
    formatClock,
    stripTokenFromUrl,
    buildFolderManifest,
    createController
  };

  startBrowserUi();
}());
