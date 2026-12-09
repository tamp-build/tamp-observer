import { defineConfig } from "vite";

// The Blazor connector's browser module (TOBS-22): src/lib/connector/blazor.ts and what it imports (the SPA's own
// rrweb recorder and capture rules, so the connector ships the same recorder rather than a fork), bundled into one
// self-contained ES module inside the package's static web assets. The file name is the Blazor JS initializer
// convention, <PackageId>.lib.module.js, so a Blazor app loads it with no script tag.
//
// The output is committed: the .NET lanes (Compile, Pack, the release) have no Node toolchain, and the package
// must ship the module. `ConnectorBundle` regenerates it; `ConnectorBundleCheck` fails when it is stale.
export default defineConfig({
  // Library mode leaves import.meta.env.VITE_API_BASE empty: the connector always passes its own ingest URLs.
  build: {
    lib: {
      entry: "src/lib/connector/blazor.ts",
      formats: ["es"],
      fileName: () => "Tamp.Observer.Connector.Blazor.lib.module.js",
    },
    outDir: "../src/Tamp.Observer.Connector.Blazor/wwwroot",
    // The package's wwwroot holds only this file, but never wipe a directory outside the frontend.
    emptyOutDir: false,
    copyPublicDir: false,
    sourcemap: false,
    target: "es2020",
    rollupOptions: {
      output: { inlineDynamicImports: true },
    },
  },
});
