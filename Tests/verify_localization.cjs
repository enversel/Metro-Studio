const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const ts = require("../UI/node_modules/typescript");

const root = path.resolve(__dirname, "..");
const catalog = path.join(root, "Lang");
const locales = ["de-DE", "en-US", "es-ES", "fr-FR", "ja-JP", "ko-KR", "pl-PL", "pt-BR", "ru-RU", "zh-HANS"];
assert.deepEqual(fs.readdirSync(catalog).filter((x) => x.endsWith(".json")).sort(), locales.map((x) => x + ".json"));
const read = (locale) => JSON.parse(fs.readFileSync(path.join(catalog, locale + ".json"), "utf8"));
const en = read("en-US");
const placeholders = (s) => [...s.matchAll(/\{\d+\}/g)].map((m) => m[0]).sort();
const countKeys = ["overlay.platforms", "overlay.exits"];
for (const locale of locales) {
  const pack = read(locale);
  const keys = Object.keys(en);
  if (locale === "pl-PL" || locale === "ru-RU") {
    for (const key of countKeys) {
      for (const form of ["one", "few", "many"]) {
        keys.push(key + "." + form);
        assert.deepEqual(placeholders(pack[key + "." + form]), ["{0}"]);
      }
    }
  }
  assert.deepEqual(Object.keys(pack).sort(), keys.sort(), locale);
  for (const [key, value] of Object.entries(en)) {
    assert.ok(typeof pack[key] === "string" && pack[key].trim(), locale + " " + key);
    assert.deepEqual(placeholders(pack[key]), placeholders(value), locale + " " + key);
  }
  for (const key of ["mod.name", "toolbar.button", "overlay.title", "settings.section"]) {
    assert.equal(pack[key], "Metro Studio");
  }
}
const source = fs.readFileSync(path.join(root, "UI/src/mods/locale-format.ts"), "utf8");
const js = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS } }).outputText;
const formats = {};
new Function("exports", "Intl", js)(formats, Intl);
const { formatGameNumber, formatGameText, stationCountForm } = formats;
assert.equal(formatGameNumber(2.5, "de-DE"), "2,5");
assert.equal(formatGameNumber(2.5, "zh-HANS"), "2.5");
assert.equal(formatGameText("{1} / {0} / {0}", "fr-FR", [2.5, -20]), "-20 / 2,5 / 2,5");
assert.deepEqual([0,1,2,4,5,11,12,21,22].map(n => stationCountForm(n, "pl-PL")),
  ["many","one","few","few","many","many","many","many","few"]);
assert.deepEqual([0,1,2,4,5,11,12,21,22].map(n => stationCountForm(n, "ru-RU")),
  ["many","one","few","few","many","many","many","one","few"]);
const noIntl = {};
new Function("exports", "Intl", js)(noIntl, undefined);
assert.equal(noIntl.formatGameNumber(2.5, "pt-BR"), "2,5");
assert.equal(noIntl.formatGameNumber(2.5, "ja-JP"), "2.5");
console.log(`${locales.length} catalogs: all ${Object.keys(en).length} base keys, token parity, formatting and count forms verified.`);
