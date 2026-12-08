import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import { test } from "node:test";
import { labelCompatibilityImages } from "../tools/readme/compatibility-badges.mjs";

const root = fileURLToPath(new URL("../", import.meta.url));
const bridge = fileURLToPath(
  new URL("../tools/readme/canonicalize.mjs", import.meta.url),
);
const readme = new URL("../README.md", import.meta.url);
function canonicalize(
  content,
  { path = "README.md", requestId = "oni-readme" } = {},
) {
  const original = readFileSync(readme);
  const document = {
    path,
    requestId,
    contentBase64: Buffer.from(content).toString("base64"),
  };
  const response = spawnSync(process.execPath, [bridge, root], {
    input: JSON.stringify(document),
    encoding: "utf8",
    timeout: 40_000,
    maxBuffer: 8_388_608,
  });
  assert.ifError(response.error);
  assert.deepEqual(readFileSync(readme), original);
  return response;
}

test("domain badge labels affect actual images while preserving literal code and unknown labels", () => {
  const base =
    "https://raw.githubusercontent.com/MaksymShostak/oxygen-not-included/main/docs/badges/";
  const files = [
    "VanillaYes.png",
    "Dlc1Yes.png",
    "Dlc2Yes.png",
    "Dlc3Yes.png",
    "Dlc4Yes.png",
    "Dlc5Yes.png",
  ];
  const labels = [
    "Base game supported",
    "Spaced Out! supported",
    "The Frosty Planet Pack supported",
    "The Bionic Booster Pack supported",
    "The Prehistoric Planet Pack supported",
    "The Aquatic Planet Pack supported",
  ];
  for (const [index, file] of files.entries()) {
    const url = base + file;
    const literal = `![](${url})`;
    const input = `${literal}\n\n\`\`\`\n${literal}\n\`\`\`\n\n\`${literal}\`\n`;
    const output = labelCompatibilityImages(input);
    assert.ok(output.includes(`![${labels[index]}](${url})`));
    assert.ok(output.includes(`\`\`\`\n${literal}\n\`\`\``));
    assert.ok(output.includes(`\`${literal}\``));
  }
  const unknown = `![](https://example.org/unknown.png) ![Owner label](${base}Dlc1Yes.png)\n`;
  assert.equal(labelCompatibilityImages(unknown), unknown);
});

test("README bridge returns only the versioned response for a checked format", () => {
  const requestId = "oni-readme-format";
  const response = canonicalize("#  Owner\n\nText.\n", { requestId });
  assert.equal(response.status, 0, response.stderr);
  assert.deepEqual(JSON.parse(response.stdout), {
    protocolVersion: 1,
    path: "README.md",
    requestId,
    contentBase64: Buffer.from("# Owner\n\nText.\n").toString("base64"),
  });
});

test("README bridge refuses missing image alternatives before replacement", () => {
  const input = "# Owner\n\n![](https://example.org/unknown.png)\n";
  const response = canonicalize(input);
  assert.equal(response.status, 1, response.stderr);
  assert.equal(response.stdout, "");
  assert.match(
    response.stderr,
    /README format failed.*markdown\/require-alt-text/,
  );
});

test("README bridge does not mistake a completed format for a passing NFC check", () => {
  const input = "# Owner\n\nCafe\u0301.\n";
  const response = canonicalize(input);
  assert.equal(response.status, 1, response.stderr);
  assert.equal(response.stdout, "");
  assert.match(response.stderr, /README check failed.*quality\/non-nfc-prose/);
});

test("README bridge reports a formatter error before the document was admitted", () => {
  const response = canonicalize("# Owner\n", { path: "" });
  assert.equal(response.status, 2, response.stderr);
  assert.equal(response.stdout, "");
  assert.match(response.stderr, /README format failed.*UNSAFE_PATH/);
});
