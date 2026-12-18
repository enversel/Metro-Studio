// Standard CS2 UI module build: bundles src/index.tsx into the local
// Mods folder, next to the C# DLL. The game provides react and the
// cs2/* modules at runtime, so they stay external.
const path = require("path");
const MOD = require("./mod.json");
const MiniCssExtractPlugin = require("mini-css-extract-plugin");

const CSII_USERDATAPATH = process.env.CSII_USERDATAPATH;
const RELEASE_OUTPUT = process.env.METRO_STUDIO_UI_OUTPUT;
if (!CSII_USERDATAPATH && !RELEASE_OUTPUT) {
  throw "CSII_USERDATAPATH environment variable is not set, ensure the CSII Modding Toolchain is installed correctly";
}

const OUTPUT_DIR = `${CSII_USERDATAPATH}\\Mods\\${MOD.id}`;

module.exports = {
  mode: "production",
  entry: {
    [MOD.id]: "./src/index.tsx",
  },
  externalsType: "window",
  externals: {
    react: "React",
    "react-dom": "ReactDOM",
    "cs2/modding": "cs2/modding",
    "cs2/api": "cs2/api",
    "cs2/l10n": "cs2/l10n",
    "cs2/ui": "cs2/ui",
  },
  module: {
    rules: [
      {
        test: /\.tsx?$/,
        use: "ts-loader",
        exclude: /node_modules/,
      },
      {
        test: /\.css$/,
        include: path.join(__dirname, "src"),
        use: [
          MiniCssExtractPlugin.loader,
          {
            loader: "css-loader",
            options: {
              url: true,
              modules: {
                auto: true,
                exportLocalsConvention: "camelCase",
                localIdentName: "[local]_[hash:base64:3]",
              },
            },
          },
        ],
      },
      {
        test: /\.(png|jpe?g|gif|svg)$/i,
        type: "asset/resource",
        generator: {
          filename: "images/[name][ext][query]",
        },
      },
    ],
  },
  resolve: {
    extensions: [".tsx", ".ts", ".js"],
    modules: ["node_modules", path.join(__dirname, "src")],
    alias: {
      "mod.json": path.resolve(__dirname, "mod.json"),
    },
  },
  output: {
    path: RELEASE_OUTPUT ? path.resolve(RELEASE_OUTPUT) : path.resolve(__dirname, OUTPUT_DIR),
    library: {
      type: "module",
    },
    publicPath: "coui://ui-mods/",
  },
  experiments: {
    outputModule: true,
  },
  plugins: [new MiniCssExtractPlugin()],
};
