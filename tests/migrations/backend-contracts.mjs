import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";
import path from "node:path";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const migrationPaths = [
    ["sqlite", path.join(root, "data/sql/sqlite/004_realtime_outbox.sql")],
    ["mysql", path.join(root, "data/sql/mysql/004_realtime_outbox.sql")],
    ["kingbase", path.join(root, "data/sql/kingbase/004_realtime_outbox.sql")],
];
const expectedColumns = [
    "id",
    "event_type",
    "conversation_id",
    "assistant_config_id",
    "created_at",
    "due_at",
    "lease_id",
    "lease_until",
    "attempts",
    "published_at",
    "last_failure",
    "version",
];

for (const [provider, filePath] of migrationPaths) {
    const source = await readFile(filePath, "utf8");
    const normalized = source.replace(/["`]/g, "").toLowerCase().replace(/\s+/g, " ");
    const table = normalized.match(/create table cs_realtime_outbox\s*\(([\s\S]*?)\);/);
    assert.ok(table, `${provider} migration must create cs_realtime_outbox`);
    const columns = table[1]
        .split(",")
        .map((line) => line.trim().match(/^([a-z_]+)\s+(?:text|varchar\(\d+\)|character varying\(\d+\)|datetime\(\d+\)|timestamp without time zone|integer|int|bigint)/)?.[1])
        .filter(Boolean);
    assert.deepEqual(columns, expectedColumns, `${provider} migration columns and order must match the Outbox model`);
    assert.match(normalized, /check\s*\(\s*id\s*<>\s*''\s+and\s+version\s*>=\s*1\s*\)/, `${provider} migration must reject empty IDs and invalid versions`);
    assert.match(normalized, /check\s*\(\s*attempts\s*>=\s*0\s*\)/, `${provider} migration must reject negative attempts`);
    assert.match(normalized, /create index ix_cs_realtime_outbox_published_at_due_at_created_at on cs_realtime_outbox\s*\(\s*published_at\s*,\s*due_at\s*,\s*created_at\s*\)/, `${provider} migration must index due-event selection`);
    assert.doesNotMatch(normalized, /\b(drop table|truncate table)\b/, `${provider} migration must preserve existing data`);
}

const context = await readFile(path.join(root, "src/AI.Customer.Service.Infrastructure/Persistence/CustomerServiceDbContext.cs"), "utf8");
assert.match(context, /Configure<RealtimeOutbox>\(model,\s*"cs_realtime_outbox"\)/, "EF mapping must use the shared Outbox table name");
assert.match(context, /Entity<RealtimeOutbox>\(\)\.HasIndex\(x\s*=>\s*new\s*\{\s*x\.PublishedAt,\s*x\.DueAt,\s*x\.CreatedAt\s*\}\)/, "EF mapping must match the provider migration index");

process.stdout.write("PASS SQLite, MySQL, and Kingbase Outbox migrations match the EF model and preserve existing data.\n");
