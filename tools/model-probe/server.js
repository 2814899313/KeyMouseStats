#!/usr/bin/env node
"use strict";

const http = require("node:http");
const fs = require("node:fs");
const path = require("node:path");
const crypto = require("node:crypto");
const { spawn } = require("node:child_process");

const HOST = "127.0.0.1";
const START_PORT = Number(process.env.PORT || 8787);
const MAX_REQUEST_BODY = 512 * 1024;
const MAX_RESPONSE_BODY = 5 * 1024 * 1024;
const UPSTREAM_TIMEOUT_MS = 120000;

if (typeof fetch !== "function") {
  console.error("[model-probe] Node.js 18 or newer is required (global fetch is missing).");
  process.exit(1);
}

const TOKEN = crypto.randomBytes(24).toString("base64url");
const htmlTemplate = fs.readFileSync(path.join(__dirname, "index.html"), "utf8");

if (!htmlTemplate.includes('"__PROXY_TOKEN__"')) {
  console.error("[model-probe] index.html is missing the proxy token placeholder.");
  process.exit(1);
}

const html = htmlTemplate.replace('"__PROXY_TOKEN__"', () => JSON.stringify(TOKEN));

const server = http.createServer(async (req, res) => {
  let url;
  try {
    url = new URL(req.url, `http://${req.headers.host || HOST}`);
  } catch {
    return sendJson(res, 400, { ok: false, error: "bad request url" });
  }

  if (req.method === "GET" && (url.pathname === "/" || url.pathname === "/index.html")) {
    return sendHtml(res);
  }

  if (req.method === "GET" && url.pathname === "/favicon.ico") {
    res.writeHead(204);
    return res.end();
  }

  if (req.method === "POST" && url.pathname === "/api/proxy") {
    if (req.headers["x-proxy-token"] !== TOKEN) {
      return sendJson(res, 403, { ok: false, error: "forbidden" });
    }

    let raw;
    try {
      raw = await readRequestBody(req, MAX_REQUEST_BODY);
    } catch (err) {
      return sendJson(res, 413, { ok: false, error: err.message });
    }

    let payload;
    try {
      payload = JSON.parse(raw);
    } catch {
      return sendJson(res, 400, { ok: false, error: "invalid json" });
    }

    return handleProxy(payload, res);
  }

  sendJson(res, 404, { ok: false, error: "not found" });
});

function sendHtml(res) {
  const body = Buffer.from(html, "utf8");
  res.writeHead(200, {
    "content-type": "text/html; charset=utf-8",
    "content-length": body.length,
    "cache-control": "no-store",
    "x-content-type-options": "nosniff",
    "x-frame-options": "DENY",
    "referrer-policy": "no-referrer",
    "content-security-policy": [
      "default-src 'self'",
      "script-src 'self' 'unsafe-inline'",
      "style-src 'self' 'unsafe-inline'",
      "connect-src 'self'",
      "img-src 'self' data:",
      "base-uri 'none'",
      "form-action 'none'",
      "frame-ancestors 'none'",
    ].join("; "),
  });
  res.end(body);
}

function sendJson(res, status, obj) {
  if (res.writableEnded || res.destroyed) return;
  const body = JSON.stringify(obj);
  res.writeHead(status, {
    "content-type": "application/json; charset=utf-8",
    "content-length": Buffer.byteLength(body),
    "cache-control": "no-store",
    "x-content-type-options": "nosniff",
  });
  res.end(body);
}

function readRequestBody(req, limit) {
  return new Promise((resolve, reject) => {
    let size = 0;
    const chunks = [];
    req.on("data", (chunk) => {
      size += chunk.length;
      if (size > limit) {
        reject(new Error("request body too large"));
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });
    req.on("end", () => resolve(Buffer.concat(chunks).toString("utf8")));
    req.on("error", reject);
  });
}

const BLOCKED_FORWARD_HEADERS = new Set([
  "host",
  "content-length",
  "connection",
  "accept-encoding",
  "origin",
  "referer",
  "cookie",
  "x-proxy-token",
  "sec-fetch-site",
  "sec-fetch-mode",
  "sec-fetch-dest",
  "sec-ch-ua",
  "sec-ch-ua-mobile",
  "sec-ch-ua-platform",
]);

async function handleProxy(payload, res) {
  if (!payload || typeof payload !== "object") {
    return sendJson(res, 400, { ok: false, error: "invalid payload" });
  }

  let target;
  try {
    target = new URL(payload.url);
  } catch {
    return sendJson(res, 400, { ok: false, error: "invalid target url" });
  }

  if (target.protocol !== "http:" && target.protocol !== "https:") {
    return sendJson(res, 400, { ok: false, error: "unsupported target protocol" });
  }

  const method = String(payload.method || "GET").toUpperCase();
  if (!["GET", "POST", "PUT", "PATCH", "DELETE"].includes(method)) {
    return sendJson(res, 400, { ok: false, error: "unsupported method" });
  }

  const headers = {};
  if (payload.headers && typeof payload.headers === "object") {
    for (const [key, value] of Object.entries(payload.headers)) {
      if (typeof value !== "string") continue;
      const lower = key.toLowerCase();
      if (BLOCKED_FORWARD_HEADERS.has(lower)) continue;
      headers[key] = value;
    }
  }
  if (!headers["Accept"] && !headers["accept"]) {
    headers["Accept"] = "application/json";
  }

  let body;
  if (method !== "GET" && method !== "HEAD" && payload.body != null) {
    body = typeof payload.body === "string" ? payload.body : JSON.stringify(payload.body);
    if (!headers["Content-Type"] && !headers["content-type"]) {
      headers["Content-Type"] = "application/json";
    }
  }

  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(new Error("upstream timeout")), UPSTREAM_TIMEOUT_MS);
  const onClose = () => {
    if (!res.writableEnded) controller.abort(new Error("client disconnected"));
  };
  res.on("close", onClose);

  const started = Date.now();
  try {
    const upstream = await fetch(target, {
      method,
      headers,
      body,
      signal: controller.signal,
      redirect: "follow",
    });

    let text = await upstream.text();
    if (text.length > MAX_RESPONSE_BODY) {
      text = text.slice(0, MAX_RESPONSE_BODY);
    }

    const elapsed = Date.now() - started;
    console.log(`[model-probe] ${method} ${target.origin}${target.pathname} -> ${upstream.status} ${elapsed}ms`);

    sendJson(res, 200, {
      ok: true,
      status: upstream.status,
      statusText: upstream.statusText,
      headers: {
        "content-type": upstream.headers.get("content-type") || "",
      },
      body: text,
      latencyMs: elapsed,
    });
  } catch (err) {
    const elapsed = Date.now() - started;
    const reason = controller.signal.aborted
      ? String(controller.signal.reason?.message || "请求超时或已取消")
      : String(err?.cause?.message || err?.message || err);
    console.log(`[model-probe] ${method} ${target.origin}${target.pathname} -> error ${elapsed}ms (${reason})`);
    sendJson(res, 502, { ok: false, error: reason });
  } finally {
    clearTimeout(timer);
    res.off("close", onClose);
  }
}

function listen(port, attempt = 0) {
  const onError = (err) => {
    server.off("error", onError);
    if (err.code === "EADDRINUSE" && attempt < 20) {
      setTimeout(() => listen(port + 1, attempt + 1), 50);
      return;
    }
    console.error(`[model-probe] Failed to start server: ${err.message}`);
    process.exit(1);
  };

  server.once("error", onError);
  server.listen(port, HOST, () => {
    server.off("error", onError);
    const url = `http://${HOST}:${port}/`;
    console.log(`[model-probe] Ready: ${url}`);
    console.log("[model-probe] Press Ctrl+C to stop.");
    if (process.argv.includes("--open")) openBrowser(url);
  });
}

function openBrowser(url) {
  try {
    let command;
    let args;
    if (process.platform === "win32") {
      command = "cmd";
      args = ["/c", "start", "", url];
    } else if (process.platform === "darwin") {
      command = "open";
      args = [url];
    } else {
      command = "xdg-open";
      args = [url];
    }
    const child = spawn(command, args, { detached: true, stdio: "ignore", windowsHide: true });
    child.unref();
  } catch (err) {
    console.warn(`[model-probe] Could not open browser: ${err.message}`);
  }
}

for (const signal of ["SIGINT", "SIGTERM"]) {
  process.on(signal, () => {
    console.log("\n[model-probe] Stopping...");
    server.close(() => process.exit(0));
    setTimeout(() => process.exit(0), 1000).unref();
  });
}

listen(START_PORT);
