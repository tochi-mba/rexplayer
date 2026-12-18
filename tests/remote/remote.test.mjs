import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";

const remoteJsPath = path.resolve(
  import.meta.dirname,
  "../../src/Rex.Media.AppCore/Remote/WebAssets/remote.js"
);
const code = fs.readFileSync(remoteJsPath, "utf8");
vm.runInThisContext(code, { filename: remoteJsPath });
const api = globalThis.__RexRemote;

test("stripTokenFromUrl extracts token and strips it cleanly", () => {
  const res = api.stripTokenFromUrl("http://192.168.1.20:45870/?token=abc123&tab=library");
  assert.equal(res.token, "abc123");
  assert.equal(res.cleanPath, "/?tab=library");

  const none = api.stripTokenFromUrl("http://192.168.1.20:45870/");
  assert.equal(none.token, null);
  assert.equal(none.cleanPath, "/");
});

test("media kind and clock formatting helpers work across formats", () => {
  assert.equal(api.kindOf("movie.mkv", "video/x-matroska"), "Video");
  assert.equal(api.kindOf("track.flac", "audio/flac"), "Music");
  assert.equal(api.kindOf("photo.webp", "image/webp"), "Picture");
  assert.equal(api.isMediaFile("notes.txt", "text/plain"), false);
  assert.equal(api.isMediaFile("clip.mp4", ""), true);
  assert.equal(api.formatClock(65), "1:05");
  assert.equal(api.formatClock(3661), "1:01:01");
});

test("controller pairs with PIN, sends commands, and syncs/uploads phone watched folders", async () => {
  const calls = [];
  const fakeFetch = async (url, opts) => {
    calls.push({ url, method: opts.method, headers: opts.headers, body: opts.body });
    if (url === "/api/v1/pair") {
      return {
        ok: true,
        status: 200,
        json: async () => ({
          ok: true,
          deviceId: "dev-1",
          deviceName: "Pixel",
          deviceKind: "phone",
          token: "tok-xyz",
          hostName: "LivingPC"
        })
      };
    }
    if (url === "/api/v1/phone/upload") {
      return {
        ok: true,
        status: 200,
        json: async () => ({
          ok: true,
          itemId: "m_1234",
          title: "clip",
          streamUrl: "/api/v1/media/m_1234",
          playOn: "tv"
        })
      };
    }
    return { ok: true, status: 200, json: async () => ({ ok: true }) };
  };

  const ctrl = api.createController({ fetch: fakeFetch });
  const paired = await ctrl.pairWithPin("482910", "Pixel");
  assert.equal(paired.deviceId, "dev-1");
  assert.equal(ctrl.store.token, "tok-xyz");

  await ctrl.sendCommand({ action: "play-item", itemId: "m_99", outputTarget: "tv" });
  const cmdCall = calls.at(-1);
  assert.equal(cmdCall.url, "/api/v1/command");
  assert.equal(cmdCall.headers["X-Rex-Token"], "tok-xyz");

  const folder = {
    id: "pf-1",
    name: "Camera Roll",
    shared: true,
    files: [
      { id: "f1", name: "holiday.mp4", kind: "Video", sizeBytes: 1024, mimeType: "video/mp4", file: new Uint8Array([1, 2, 3]) }
    ]
  };
  ctrl.store.phoneFolders.push(folder);
  const reply = await ctrl.uploadPhoneFile(folder, folder.files[0], "tv");
  assert.equal(reply.itemId, "m_1234");
  assert.equal(folder.files[0].uploadedItemId, "m_1234");

  const manifestCall = calls.at(-1);
  assert.equal(manifestCall.url, "/api/v1/devices/folders");
  const parsedManifest = JSON.parse(manifestCall.body);
  assert.equal(parsedManifest.folders[0].files[0].uploadedItemId, "m_1234");
});
