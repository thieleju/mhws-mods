#!/usr/bin/env node
// Builds reframework/plugins/HunterSlice.dll (NativeAOT); --deploy also copies it and the assets into the game.

const fs = require("fs");
const os = require("os");
const path = require("path");
const crypto = require("crypto");
const { execFileSync } = require("child_process");

const REFRAMEWORK = {
  url: "https://github.com/praydog/REFramework-nightly/releases/download/nightly-01466-898a2848404dd38e103099e07f9bd23300672d5d/csharp-api.zip",
  sha256: "147314d32c9a0e28100092b197e8b55d5e4616f8d6419493acefe2e6e6e983d4",
};
// must be REFramework's Lua version, the plugin works on its lua_State
const LUA = {
  version: "5.4.3",
  sha256: "f8612276169e3bfcbcfb8f226195bfc6e466fe13042f1076cbde92b7ec96bbfb",
};
const LUA_CORE = [
  "lapi", "lcode", "lctype", "ldebug", "ldo", "ldump", "lfunc", "lgc", "llex", "lmem", "lobject", "lopcodes",
  "lparser", "lstate", "lstring", "ltable", "ltm", "lundump", "lvm", "lzio",
];

const modDir = path.resolve(__dirname, "..");
const cacheDir = path.join(modDir, ".cache");
const csharpApiDir = path.join(cacheDir, "nightly-01466");
const luaDir = path.join(cacheDir, "lua");
const luaLib = path.join(luaDir, "lua54.lib");
const project = path.join(modDir, "csharp", "HunterSlice.csproj");
const outDll = path.join(modDir, "reframework", "plugins", "HunterSlice.dll");
const windows = process.platform === "win32";
// Git Bash puts GNU tar first in PATH, which reads "D:\..." as a remote host
const tar = windows ? path.join(process.env.SystemRoot || "C:\\Windows", "System32", "tar.exe") : "tar";

function log(message) {
  console.log(`hunter_slice: ${message}`);
}

function run(command, args) {
  execFileSync(command, args, {
    stdio: "inherit",
    env: { ...process.env, DOTNET_CLI_TELEMETRY_OPTOUT: "1", DOTNET_NOLOGO: "1" },
  });
}

function sha256(file) {
  return crypto.createHash("sha256").update(fs.readFileSync(file)).digest("hex");
}

async function download(url, file, expected) {
  if (fs.existsSync(file) && sha256(file) === expected) return;
  log(`downloading ${url}`);
  const response = await fetch(url);
  if (!response.ok) throw new Error(`download failed: HTTP ${response.status} ${url}`);
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, Buffer.from(await response.arrayBuffer()));
  const actual = sha256(file);
  if (actual !== expected) throw new Error(`checksum mismatch for ${url}: ${actual}`);
}

async function fetchCsharpApi() {
  const stamp = path.join(csharpApiDir, ".done");
  if (fs.existsSync(stamp)) return;
  const zip = path.join(csharpApiDir, "csharp-api.zip");
  await download(REFRAMEWORK.url, zip, REFRAMEWORK.sha256);
  if (windows) run(tar, ["-xf", zip, "-C", csharpApiDir]);
  else run("unzip", ["-q", "-o", zip, "reframework/plugins/*", "-d", csharpApiDir]);
  fs.writeFileSync(stamp, "");
}

async function buildLua() {
  const stamp = path.join(luaDir, ".done");
  if (fs.existsSync(luaLib) && fs.existsSync(stamp) && fs.readFileSync(stamp, "utf-8") === LUA.version) return;
  const archive = path.join(luaDir, `lua-${LUA.version}.tar.gz`);
  await download(`https://www.lua.org/ftp/lua-${LUA.version}.tar.gz`, archive, LUA.sha256);
  run(tar, ["-xzf", archive, "-C", luaDir]);

  const srcDir = path.join(luaDir, `lua-${LUA.version}`, "src");
  const winLibs = process.env.WINLIBS_DIR;
  const includes = winLibs
    ? ["-isystem", path.join(winLibs, "crt", "include"), "-isystem", path.join(winLibs, "sdk", "include", "ucrt")]
    : [];
  const objDir = fs.mkdtempSync(path.join(os.tmpdir(), "hunter-slice-lua-"));
  try {
    const objects = LUA_CORE.map((name) => {
      const obj = path.join(objDir, `${name}.obj`);
      run("clang", ["--target=x86_64-pc-windows-msvc", "-O2", "-fms-runtime-lib=static", ...includes,
        "-c", path.join(srcDir, `${name}.c`), "-o", obj]);
      return obj;
    });
    run("llvm-lib", ["/nologo", `/out:${luaLib}`, ...objects]);
  } finally {
    fs.rmSync(objDir, { recursive: true, force: true });
  }
  fs.writeFileSync(stamp, LUA.version);
}

function findDotnet() {
  for (const dir of [process.env.DOTNET_ROOT, path.join(os.homedir(), ".dotnet")]) {
    const dotnet = dir && path.join(dir, windows ? "dotnet.exe" : "dotnet");
    if (dotnet && fs.existsSync(dotnet)) return dotnet;
  }
  return "dotnet";
}

async function build() {
  if (!windows) {
    const xwin = path.join(os.homedir(), ".xwin");
    if (!process.env.WINLIBS_DIR && fs.existsSync(xwin)) process.env.WINLIBS_DIR = xwin;
    if (!process.env.WINLIBS_DIR) {
      throw new Error("building on Linux needs the Windows libraries from `xwin splat` (WINLIBS_DIR, default ~/.xwin)");
    }
  }
  await fetchCsharpApi();
  await buildLua();

  const outDir = fs.mkdtempSync(path.join(os.tmpdir(), "hunter-slice-build-"));
  try {
    run(findDotnet(), ["publish", project, "-nologo", "-c", "Release", "-o", outDir]);
    fs.mkdirSync(path.dirname(outDll), { recursive: true });
    fs.copyFileSync(path.join(outDir, "HunterSlice.dll"), outDll);
  } finally {
    fs.rmSync(outDir, { recursive: true, force: true });
  }
  log(`built ${outDll} (${fs.statSync(outDll).size} bytes)`);
}

// copies the DLL and the assets into the game
function deploy() {
  const gameDir = process.env.MHWILDS_DIR
    || path.join(os.homedir(), ".local", "share", "Steam", "steamapps", "common", "MonsterHunterWilds");
  const gameReframework = path.join(gameDir, "reframework");
  if (!fs.existsSync(path.join(gameReframework, "plugins"))) {
    throw new Error(`no reframework/plugins in ${gameDir} (set MHWILDS_DIR)`);
  }
  for (const rel of ["fonts/hunter_slice", "images/hunter_slice", "data/hunter_slice/maps"]) {
    const target = path.join(gameReframework, rel);
    if (fs.lstatSync(target, { throwIfNoEntry: false })?.isSymbolicLink()) fs.unlinkSync(target);
    fs.cpSync(path.join(modDir, "reframework", rel), target, { recursive: true, force: true });
  }
  // new file + rename: a running game keeps its mapped copy
  const dll = path.join(gameReframework, "plugins", "HunterSlice.dll");
  fs.copyFileSync(outDll, dll + ".tmp");
  fs.renameSync(dll + ".tmp", dll);
  log(`deployed to ${gameReframework}, restart the game to load it`);
}

async function main() {
  // the release workflow builds the DLL on a Windows runner and passes it in
  if (process.env.PREBUILT_PLUGIN === "1") {
    if (!fs.existsSync(outDll)) throw new Error(`PREBUILT_PLUGIN is set but ${outDll} is missing`);
    log(`using prebuilt ${outDll}`);
  } else {
    await build();
  }
  if (process.argv.includes("--deploy")) deploy();
}

main().catch((error) => {
  console.error(`hunter_slice: build failed: ${error.message}`);
  process.exit(1);
});
