import http from "node:http";
import { randomUUID, timingSafeEqual } from "node:crypto";
import { WebSocketServer, WebSocket } from "ws";

const port = Number(process.env.PORT || 8080);
const agentToken = process.env.RELAY_AGENT_TOKEN || "";
const clientToken = process.env.RELAY_CLIENT_TOKEN || "";
for (const [name, value] of [["RELAY_AGENT_TOKEN", agentToken], ["RELAY_CLIENT_TOKEN", clientToken]]) {
  if (value.length < 32) throw new Error(name + " must contain at least 32 characters.");
}
function equal(a, b) {
  const x = Buffer.from(a), y = Buffer.from(b);
  return x.length === y.length && timingSafeEqual(x, y);
}
function bearer(req, expected) {
  const h = req.headers.authorization || "";
  return h.startsWith("Bearer ") && equal(h.slice(7), expected);
}
let agent = null;
const pending = new Map();
const server = http.createServer(async (req, res) => {
  if (req.method === "GET" && req.url === "/health") {
    res.writeHead(200, { "content-type": "application/json" });
    return res.end(JSON.stringify({ status: "ok", agentConnected: !!agent }));
  }
  if (req.method !== "POST" || req.url !== "/api/command") {
    res.writeHead(404); return res.end("Not found");
  }
  if (!bearer(req, clientToken)) {
    res.writeHead(401); return res.end("Unauthorized");
  }
  let raw = "";
  for await (const chunk of req) {
    raw += chunk;
    if (raw.length > 1_100_000) { res.writeHead(413); return res.end("Payload too large"); }
  }
  let command;
  try { command = JSON.parse(raw); } catch { res.writeHead(400); return res.end("Invalid JSON"); }
  const allowed = new Set(["GET /files", "GET /file", "PUT /file", "POST /validate"]);
  if (!allowed.has(String(command.method || "") + " " + String(command.path || "").split("?")[0])) {
    res.writeHead(400); return res.end("Command not allowed");
  }
  if (!agent || agent.readyState !== WebSocket.OPEN) {
    res.writeHead(503); return res.end("Local companion is offline");
  }
  const id = randomUUID();
  const timer = setTimeout(() => {
    pending.delete(id);
    if (!res.headersSent) { res.writeHead(504); res.end("Local companion timed out"); }
  }, 65000);
  pending.set(id, { res, timer });
  agent.send(JSON.stringify({ type: "request", id, method: command.method, path: command.path, body: command.body ?? null }));
});
const wss = new WebSocketServer({ noServer: true, maxPayload: 1_200_000 });
server.on("upgrade", (req, socket, head) => {
  if (req.url !== "/agent" || !bearer(req, agentToken)) {
    socket.write("HTTP/1.1 401 Unauthorized\r\n\r\n"); socket.destroy(); return;
  }
  wss.handleUpgrade(req, socket, head, ws => wss.emit("connection", ws, req));
});
wss.on("connection", ws => {
  if (agent && agent.readyState === WebSocket.OPEN) agent.close(4001, "Replaced by a newer companion");
  agent = ws;
  ws.on("message", data => {
    let msg;
    try { msg = JSON.parse(data.toString()); } catch { return; }
    if (msg.type !== "response" || typeof msg.id !== "string") return;
    const item = pending.get(msg.id);
    if (!item) return;
    pending.delete(msg.id); clearTimeout(item.timer);
    const status = Number.isInteger(msg.status) && msg.status >= 200 && msg.status <= 599 ? msg.status : 502;
    item.res.writeHead(status, { "content-type": "application/json" });
    item.res.end(JSON.stringify(msg.body ?? {}));
  });
  ws.on("close", () => {
    if (agent === ws) agent = null;
    for (const [id, item] of pending) {
      clearTimeout(item.timer); pending.delete(id);
      if (!item.res.headersSent) { item.res.writeHead(503); item.res.end("Local companion disconnected"); }
    }
  });
  ws.on("error", () => {});
});
server.listen(port, "0.0.0.0", () => console.log("Godot AI Studio relay listening on " + port));
