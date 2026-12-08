import { readFileSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
const require = createRequire(process.env.BRAND_NODE_MODULES + "/");
const { Resvg } = require("@resvg/resvg-js");
const jobs = JSON.parse(readFileSync(process.argv[2], "utf8"));
const fontFiles = (process.env.BRAND_FONTS || "").split(":").filter(Boolean);
for (const job of jobs) {
  const svg = job.svg ?? readFileSync(job.in, "utf8");
  const r = new Resvg(svg, {
    fitTo: { mode: "width", value: job.width },
    font: { fontFiles, loadSystemFonts: false, defaultFontFamily: "Inter" },
    shapeRendering: 2,
  });
  writeFileSync(job.out, r.render().asPng());
}
