const assert = require("node:assert/strict");
const fs = require("node:fs");
const ts = require("../UI/node_modules/typescript");

const source = fs.readFileSync(require.resolve("../UI/src/mods/panel.tsx"), "utf8");
const js = ts.transpileModule(source, { compilerOptions: {
  jsx: ts.JsxEmit.ReactJSX, module: ts.ModuleKind.CommonJS,
} }).outputText;
const values = {
  panelOpen$: true, phase$: 2, platformCount$: 2, undergroundCount$: 2,
  exitCount$: 3, canAdvance$: true, validationOk$: true, buildStatus$: "",
  exitAsset$: 2, stockStairsAvailable$: true, typeTwoAvailable$: true,
  walkDiag$: "99:98=1", builtWalkDiag$: "97:96=1",
};
let picked;
const views = {
  "react": { useEffect() {}, useRef: (current) => ({ current }),
    useState: (initial) => [initial === false ? true : initial, () => {}] },
  "react/jsx-runtime": { jsx: (tag, props) => ({ tag, props }), jsxs: (tag, props) => ({ tag, props }) },
  "cs2/api": { useValue: (binding) => values[binding] },
  "./bindings": new Proxy({ setExitAsset: (id) => { picked = id; } },
    { get: (target, key) => target[key] ?? key }),
  "./panel.module.css": { default: new Proxy({}, { get: (_, key) => key }) },
  "./text": { useText: () => (key, fallback, ...args) =>
    fallback.replace(/\{(\d+)\}/g, (_, i) => args[i]) },
};
const exportsForTest = {};
new Function("require", "exports", "window", js)(
  (id) => views[id], exportsForTest, { innerHeight: 1080, innerWidth: 1920 });
const panel = exportsForTest.MetroStudioPanel;
function flatten(node) {
  if (Array.isArray(node)) return node.flatMap(flatten);
  if (!node || typeof node !== "object") return [];
  if (typeof node.tag === "function") return flatten(node.tag(node.props));
  return [node, ...flatten(node.props.children)];
}
const has = (nodes, className) => nodes.some((node) => node.props.className === className);
const option = (nodes, label) => nodes.find((node) =>
  node.props.className === "assetOption" && node.props.children[0] === label);
let nodes = flatten(panel());
assert.equal(nodes.filter((node) => node.props.className === "assetOption").length, 3);
assert.equal(option(nodes, "Exit 1").props.disabled, false);
const stock = option(nodes, "Vanilla Exit");
assert.equal(stock.props["aria-pressed"], true);
assert.equal(stock.props.disabled, false);
stock.props.onClick();
assert.equal(picked, 2);
values.typeTwoAvailable$ = false;
nodes = flatten(panel());
assert.equal(option(nodes, "Exit 2").props.disabled, true);
assert.equal(option(nodes, "Vanilla Exit").props.disabled, false);
values.stockStairsAvailable$ = false;
assert.equal(option(flatten(panel()), "Vanilla Exit").props.disabled, true);

for (const phase of [3, 4]) {
  values.phase$ = phase;
  for (const platformCount of [2, 0]) {
    values.platformCount$ = platformCount;
    nodes = flatten(panel());
    assert.equal(has(nodes, "assetPicker"), false);
    assert.equal(has(nodes, "diagTitle"), false);
    assert.equal(has(nodes, "diagRow"), false);
    assert.equal(has(nodes, "counts"), true);
  }
}
values.phase$ = 1;
assert.equal(has(flatten(panel()), "diagRow"), true, "built-station audit remains available");
console.log("Entrance picker IDs and availability, phase 3/4 overlay, and built audit verified.");
