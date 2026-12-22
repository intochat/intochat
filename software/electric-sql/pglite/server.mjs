import fs from "node:fs";
import path from "node:path";
import net from "node:net";
import { PGlite } from "@electric-sql/pglite";
import { vector } from "@electric-sql/pglite/vector";
import { PGLiteSocketServer } from "@electric-sql/pglite-socket";

function parseArgs(argv) {
  const opts = {
    dataDir: "memory://",
    host: "127.0.0.1",
    port: 0,
    unixSocket: null,
    relaxedDurability: false,
    watchStdin: true,
  };
  for (let i = 2; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--data-dir" && i + 1 < argv.length) opts.dataDir = argv[++i];
    else if (arg === "--host" && i + 1 < argv.length) opts.host = argv[++i];
    else if (arg === "--port" && i + 1 < argv.length) opts.port = Number(argv[++i]);
    else if (arg === "--unix-socket" && i + 1 < argv.length) opts.unixSocket = argv[++i];
    else if (arg === "--relaxed-durability") opts.relaxedDurability = true;
    else if (arg === "--no-watch-stdin") opts.watchStdin = false;
  }
  return opts;
}

const opts = parseArgs(process.argv);

if (opts.dataDir !== "memory://" && !opts.dataDir.startsWith("memory://")) {
  fs.mkdirSync(opts.dataDir, { recursive: true });
}

if (opts.unixSocket && fs.existsSync(opts.unixSocket)) {
  try {
    fs.unlinkSync(opts.unixSocket);
  } catch {
    // ignore stale socket cleanup failure
  }
}

const db = await PGlite.create({
  dataDir: opts.dataDir,
  relaxedDurability: opts.relaxedDurability,
  extensions: { vector },
});

await db.exec("ALTER ROLE postgres WITH PASSWORD 'postgres';");
await db.exec("CREATE EXTENSION IF NOT EXISTS plpgsql;");
try {
  await db.exec("CREATE EXTENSION IF NOT EXISTS vector;");
} catch {
  // vector extension optional if unavailable in build
}

let server;
if (opts.unixSocket) {
  fs.mkdirSync(path.dirname(opts.unixSocket), { recursive: true });
  server = new PGLiteSocketServer({
    db,
    path: opts.unixSocket,
  });
  await server.start();
  try {
    fs.chmodSync(opts.unixSocket, 0o600);
  } catch {
    // ignore on non-POSIX filesystems
  }
  process.stdout.write(`INTOCHAT_PGLITE_READY unix=${opts.unixSocket}\n`);
} else {
  let boundPort = opts.port;
  if (!boundPort || boundPort === 0) {
    boundPort = await new Promise((resolve, reject) => {
      const probe = net.createServer();
      probe.unref();
      probe.on("error", reject);
      probe.listen(0, opts.host, () => {
        const addr = probe.address();
        const p = typeof addr === "object" && addr ? addr.port : 5432;
        probe.close(() => resolve(p));
      });
    });
  }
  server = new PGLiteSocketServer({
    db,
    host: opts.host,
    port: boundPort,
  });
  await server.start();
  process.stdout.write(`INTOCHAT_PGLITE_READY host=${opts.host} port=${boundPort}\n`);
}

let shuttingDown = false;
async function shutdown() {
  if (shuttingDown) return;
  shuttingDown = true;
  try {
    if (server) await server.stop();
  } catch {}
  try {
    await db.close();
  } catch {}
  if (opts.unixSocket && fs.existsSync(opts.unixSocket)) {
    try {
      fs.unlinkSync(opts.unixSocket);
    } catch {}
  }
  process.exit(0);
}

process.on("SIGINT", shutdown);
process.on("SIGTERM", shutdown);

if (opts.watchStdin) {
  process.stdin.resume();
  process.stdin.on("end", shutdown);
  process.stdin.on("close", shutdown);
  process.stdin.on("error", shutdown);
}
