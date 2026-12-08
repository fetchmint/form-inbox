// Serves the PCF test harness for one control on port 8402.
// `pcf-scripts start` always uses port 8181 and only the first control, so we start
// pcf-start's browser-sync server ourselves with the same settings.
//
// Usage (after a build): node scripts/harness.js [RuleDesigner|SubmissionViewer|SetupPage]
// or: npm start -- SetupPage
"use strict";
const fs = require("node:fs");
const net = require("node:net");
const path = require("node:path");
const browserSync = require("browser-sync"); // installed with pcf-start

const PORT = 8402;
const control = process.argv[2] || "RuleDesigner";
const codePath = path.resolve(__dirname, "..", "out", "controls", control);
if (!fs.existsSync(codePath)) {
    console.error(`No build output for '${control}' in ${codePath}. Run 'npm run build' first.`);
    process.exit(1);
}

// Fail instead of silently moving to another port.
const probe = net.createServer();
probe.once("error", () => {
    console.error(`Port ${PORT} is in use.`);
    process.exit(1);
});
probe.listen(PORT, () => {
    probe.close(() => {
        browserSync.create().init({
            online: false,
            open: false,
            notify: false,
            ui: false,
            port: PORT,
            server: {
                baseDir: codePath,
                routes: { "/": path.dirname(require.resolve("pcf-start/package.json")) },
            },
        });
    });
});
