// Fails when a control's sources changed but its manifest version didn't: Dataverse skips importing a code
// component whose version is unchanged, so the change would silently never go live.
// `node scripts/check-versions.js --update` records the current state after a version bump.
const fs = require("fs");
const path = require("path");
const crypto = require("crypto");
const root = path.join(__dirname, "..");
const controls = ["RuleDesigner", "SubmissionViewer", "SetupPage"];
const recordFile = path.join(root, "control-versions.json");

function files(dir) {
  return fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) return e.name === "generated" ? [] : files(p);
    return /\.(ts|tsx|resx|xml|css)$/.test(e.name) ? [p] : [];
  });
}

function state(control) {
  const manifest = fs.readFileSync(path.join(root, control, "ControlManifest.Input.xml"), "utf8");
  const version = manifest.match(new RegExp(`constructor="${control}" version="([^"]+)"`))[1];
  const hash = crypto.createHash("sha256");
  for (const file of [...files(path.join(root, control)), ...files(path.join(root, "shared"))].sort()) {
    const text = fs.readFileSync(file, "utf8").replace(/(constructor="\w+" version=)"[^"]+"/, '$1""');
    hash.update(path.relative(root, file) + "\0" + text);
  }
  return { version, hash: hash.digest("hex") };
}

const current = Object.fromEntries(controls.map((c) => [c, state(c)]));
if (process.argv.includes("--update")) {
  fs.writeFileSync(recordFile, JSON.stringify(current, null, 2) + "\n");
  console.log("control versions recorded");
  process.exit(0);
}
const recorded = fs.existsSync(recordFile) ? JSON.parse(fs.readFileSync(recordFile, "utf8")) : {};
const stale = controls.filter((c) => recorded[c] && recorded[c].hash !== current[c].hash && recorded[c].version === current[c].version);
if (stale.length) {
  console.error(`Code changed without a version bump: ${stale.join(", ")}. Raise the version in ControlManifest.Input.xml, then run: node scripts/check-versions.js --update`);
  process.exit(1);
}
const unrecorded = controls.filter((c) => !recorded[c] || recorded[c].hash !== current[c].hash);
if (unrecorded.length) {
  console.error(`New versions not recorded yet: ${unrecorded.join(", ")}. Run: node scripts/check-versions.js --update`);
  process.exit(1);
}
console.log("control versions OK");
