import { readFileSync } from "node:fs";
import { defineConfig } from "vite";
import { svelte } from "@sveltejs/vite-plugin-svelte";

// Plain compiled JS, no WASM, small no-runtime bundle (ADR 0014): the output in dist/ is static assets the
// .NET host can serve directly, which is what locked-down/air-gapped installs need. In dev, proxy the API so
// the SPA and backend share an origin without CORS.
const apiTarget = process.env.VITE_API_TARGET ?? "http://localhost:5080";

// The SPA version the replay recorder states on its sessions (TOBS-63).
const webVersion = (JSON.parse(readFileSync(new URL("./package.json", import.meta.url), "utf-8")) as { version?: string }).version ?? "";

export default defineConfig({
  plugins: [svelte()],
  // Under vitest, resolve Svelte's browser build: the default (server) build has no mount(), so a component test
  // could not render anything (TOBS-65). The app build is untouched.
  resolve: process.env.VITEST ? { conditions: ["browser"] } : undefined,
  define: {
    __TAMP_WEB_VERSION__: JSON.stringify(webVersion),
  },
  build: {
    outDir: "dist",
    emptyOutDir: true,
    sourcemap: true,
  },
  // Unit tests for the SPA's logic (tamp-observer#19, TOBS-51): formatting, routing, the stores, the
  // observability adapter, the error sink and the auth/transport helpers. Components are rendered only where a
  // test pins what they show (mounted into happy-dom, e.g. the issue short id, TOBS-65); layout is not asserted.
  test: {
    include: ["src/**/*.test.ts"],
    // happy-dom, not node: the router, the filter store, the observability adapter and the sink all
    // touch window/location/history/XHR at module load, so they cannot even be imported under node.
    environment: "happy-dom",
    // Every test starts from fresh fakes so one file's stubbed fetch cannot leak into another test.
    unstubGlobals: true,
    unstubEnvs: true,
    restoreMocks: true,
    coverage: {
      // v8 with vitest 4's AST-aware remapping maps cleanly through both the TypeScript source maps and
      // the Svelte compiler's maps for the runes modules (*.svelte.ts). The failure modes recorded on
      // tamp-observer#19 (v8 reporting 100% functions but 0% lines, istanbul aborting on the runes files)
      // do not reproduce since the test stack moved to vitest 4. The check is the report itself: a file
      // with partial tests shows partial, line-accurate coverage, not 0% or a blanket 100%.
      provider: "v8",
      // lcov paths are written relative to the REPO root (frontend/src/...), which is the base directory
      // the Sonar scan resolves them against. Relative to frontend/ they would not match any indexed file.
      reporter: ["text", ["lcov", { projectRoot: ".." }]],
      reportsDirectory: "../artifacts/test-results/frontend",
      // Every TypeScript source the Sonar scan indexes, tested or not: an untested file reports 0% here
      // rather than being omitted, so the percentage cannot flatter itself by only counting tested files.
      // .svelte components are not listed because Sonar does not index them as code.
      include: ["src/**/*.ts"],
      exclude: ["src/**/*.test.ts", "src/**/*.d.ts"],
    },
  },
  server: {
    proxy: {
      "/api": { target: apiTarget, changeOrigin: true },
      "/openapi": { target: apiTarget, changeOrigin: true },
      "/health": { target: apiTarget, changeOrigin: true },
    },
  },
});
