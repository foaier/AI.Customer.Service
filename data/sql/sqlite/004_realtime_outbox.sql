BEGIN TRANSACTION;

CREATE TABLE "cs_realtime_outbox" (
    "id" TEXT NOT NULL CONSTRAINT "PK_cs_realtime_outbox" PRIMARY KEY,
    "event_type" TEXT NOT NULL,
    "conversation_id" TEXT NULL,
    "assistant_config_id" TEXT NULL,
    "created_at" TEXT NOT NULL,
    "due_at" TEXT NOT NULL,
    "lease_id" TEXT NULL,
    "lease_until" TEXT NULL,
    "attempts" INTEGER NOT NULL,
    "published_at" TEXT NULL,
    "last_failure" TEXT NULL,
    "version" INTEGER NOT NULL,
    CONSTRAINT "ck_cs_realtime_outbox_scope" CHECK (id <> '' AND version >= 1),
    CONSTRAINT "ck_realtime_outbox_attempts" CHECK (attempts >= 0)
);

CREATE INDEX "IX_cs_realtime_outbox_published_at_due_at_created_at"
ON "cs_realtime_outbox" ("published_at", "due_at", "created_at");

COMMIT;
