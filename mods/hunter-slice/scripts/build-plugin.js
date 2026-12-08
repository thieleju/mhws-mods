#!/usr/bin/env node
// Release build: compiles csharp/ into reframework/plugins/managed/HunterSlice.dll against a pinned csharp-api.zip.

const fs = require("fs");
const os = require("os");
const path = require("path");
const crypto = require("crypto");
const { execFileSync } = require("child_process");

// REFramework nightly the plugin is built against (same build as the tested game install)
const REFRAMEWORK = {
  tag: "nightly-01466-898a2848404dd38e103099e07f9bd23300672d5d",
  sha256: "147314d32c9a0e28100092b197e8b55d5e4616f8d6419493acefe2e6e6e983d4",
};

const modDir = path.resolve(__dirname, "..");
const cacheDir = path.join(modDir, ".cache", REFRAMEWORK.tag.slice(0, 13));
const zipPath = path.join(cacheDir, "csharp-api.zip");
const refPluginsDir = path.join(cacheDir, "reframework", "plugins");
const project = path.join(modDir, "csharp", "HunterSlice.csproj");
const outDll = path.join(modDir, "reframework", "plugins", "managed", "HunterSlice.dll");

function sha256(file) {
  return crypto.createHash("sha256").update(fs.readFileSync(file)).digest("hex");
}

async function fetchCsharpApi() {
  if (fs.existsSync(path.join(refPluginsDir, "REFramework.NET.dll"))) return;
  fs.mkdirSync(cacheDir, { recursive: true });
  if (!fs.existsSync(zipPath) || sha256(zipPath) !== REFRAMEWORK.sha256) {
    const url = `https://github.com/praydog/REFramework-nightly/releases/download/${REFRAMEWORK.tag}/csharp-api.zip`;
    console.log(`hunter_slice: downloading ${url}`);
    const response = await fetch(url);
    if (!response.ok) throw new Error(`download failed: ${response.status} ${response.statusText}`);
    fs.writeFileSync(zipPath, Buffer.from(await response.arrayBuffer()));
  }
  const actual = sha256(zipPath);
  if (actual !== REFRAMEWORK.sha256) {
    throw new Error(`csharp-api.zip checksum mismatch: ${actual}`);
  }
  execFileSync("unzip", ["-q", "-o", zipPath, "reframework/plugins/*", "-d", cacheDir], {
    stdio: "inherit",
  });
}

function findDotnet() {
  const candidates = [];
  if (process.env.DOTNET_ROOT) candidates.push(path.join(process.env.DOTNET_ROOT, "dotnet"));
  candidates.push(path.join(os.homedir(), ".dotnet", "dotnet"));
  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) return candidate;
  }
  return "dotnet";
}

async function main() {
  await fetchCsharpApi();

  const outDir = fs.mkdtempSync(path.join(os.tmpdir(), "hunter-slice-build-"));
  try {
    execFileSync(
      findDotnet(),
      [
        "build", project, "-nologo",
        "-c", "Release",
        "-o", outDir,
        `-p:RefPluginsDir=${refPluginsDir}${path.sep}`,
      ],
      { stdio: "inherit", env: { ...process.env, DOTNET_CLI_TELEMETRY_OPTOUT: "1", DOTNET_NOLOGO: "1" } }
    );
    fs.mkdirSync(path.dirname(outDll), { recursive: true });
    fs.copyFileSync(path.join(outDir, "HunterSlice.dll"), outDll);
  } finally {
    fs.rmSync(outDir, { recursive: true, force: true });
  }

  // the merged source belongs to development only; never ship it next to the DLL
  fs.rmSync(path.join(modDir, "reframework", "plugins", "source"), { recursive: true, force: true });

  console.log(`hunter_slice: built ${outDll} (${fs.statSync(outDll).size} bytes)`);
}

main().catch((error) => {
  console.error(`hunter_slice: plugin build failed: ${error.message}`);
  process.exit(1);
});
