const path = require("node:path");
const { getDefaultConfig } = require("expo/metro-config");

const config = getDefaultConfig(__dirname);
// The shared package lives outside this folder, so Metro must watch it and resolve its
// transform helpers from the app's own node_modules.
config.watchFolders = [...(config.watchFolders ?? []), path.resolve(__dirname, "../packages/shared")];
config.resolver.nodeModulesPaths = [
  ...(config.resolver.nodeModulesPaths ?? []),
  path.resolve(__dirname, "node_modules"),
];

module.exports = config;
