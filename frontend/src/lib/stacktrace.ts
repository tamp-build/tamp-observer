// Pure presentation logic for the issue-detail stack trace (TOBS-27, README 7.2). The API does the parsing and
// symbolication (ADR 0017); this shapes its view for display: the header status, frame locations, the source
// context rows with the failing line marked, and the Symbols settings link for an unsymbolicated release.
import type { components } from "./api/schema";
import { int64 } from "./format";

export type StackView = components["schemas"]["StackTraceView"];
export type FrameView = components["schemas"]["StackFrameView"];

/** The header status: symbolicated, a release missing artifacts (warn + link), or nothing to symbolicate. */
export interface SymbolicationStatus {
  kind: "symbolicated" | "partial" | "missing" | "raw";
  /** Pill text. */
  label: string;
  /** Muted descriptor beside the pill, e.g. "source map app.min.js · 1.4.2". */
  detail: string | null;
  /** Whether to show the warning pill and the link to the Symbols settings for the release. */
  warn: boolean;
}

export function symbolicationStatus(stack: StackView): SymbolicationStatus {
  const missing = stack.missingArtifacts ?? [];
  const version = stack.version ?? null;
  const withVersion = (s: string) => (version ? `${s} · ${version}` : s);
  const missingText = `no source map for ${missing.join(", ")}`;

  if (stack.symbolicated) {
    const source = stack.source ?? "source map";
    if (missing.length > 0) {
      return { kind: "partial", label: "Partly symbolicated", detail: withVersion(`${source}; ${missingText}`), warn: true };
    }
    return { kind: "symbolicated", label: "Symbolicated", detail: withVersion(source), warn: false };
  }
  if (missing.length > 0) {
    return { kind: "missing", label: "Not symbolicated", detail: withVersion(missingText), warn: true };
  }
  return { kind: "raw", label: "Not symbolicated", detail: version ? `frames as captured · ${version}` : "frames as captured", warn: false };
}

/** Where to upload or manage the release's symbol artifacts (the project Symbols settings page). */
export function symbolsHref(projectId: string, versionId: string | null | undefined): string {
  const base = `/p/${encodeURIComponent(projectId)}/settings/symbols`;
  return versionId ? `${base}?version=${encodeURIComponent(versionId)}` : base;
}

/** "file:line:column", dropping the parts the frame does not have. */
export function frameLocation(frame: FrameView): string | null {
  if (!frame.file) return null;
  let loc = frame.file;
  if (frame.line != null) {
    loc += `:${int64(frame.line)}`;
    if (frame.column != null) loc += `:${int64(frame.column)}`;
  }
  return loc;
}

export interface ContextRow {
  /** 1-based source line number. */
  n: number;
  text: string;
  /** The line the frame points at. */
  failing: boolean;
}

/** The frame's source context as numbered rows with the failing line marked; empty when there is none. */
export function contextRows(frame: FrameView): ContextRow[] {
  const ctx = frame.context;
  if (!ctx || ctx.lines.length === 0) return [];
  const start = int64(ctx.startLine);
  const failing = frame.line != null ? int64(frame.line) : -1;
  return ctx.lines.map((text, i) => ({ n: start + i, text, failing: start + i === failing }));
}

/** In-app frames are shown expanded; framework frames collapse behind "N framework frames". */
export function splitFrames(frames: FrameView[]): { inApp: FrameView[]; framework: FrameView[] } {
  return { inApp: frames.filter((f) => f.inApp), framework: frames.filter((f) => !f.inApp) };
}
