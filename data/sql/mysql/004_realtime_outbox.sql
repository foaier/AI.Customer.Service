CREATE TABLE `cs_realtime_outbox` (
    `id` varchar(128) NOT NULL,
    `event_type` varchar(128) NOT NULL,
    `conversation_id` varchar(128) NULL,
    `assistant_config_id` varchar(128) NULL,
    `created_at` datetime(6) NOT NULL,
    `due_at` datetime(6) NOT NULL,
    `lease_id` varchar(128) NULL,
    `lease_until` datetime(6) NULL,
    `attempts` int NOT NULL,
    `published_at` datetime(6) NULL,
    `last_failure` varchar(128) NULL,
    `version` bigint NOT NULL,
    PRIMARY KEY (`id`),
    CONSTRAINT `ck_cs_realtime_outbox_scope` CHECK (id <> '' AND version >= 1),
    CONSTRAINT `ck_realtime_outbox_attempts` CHECK (attempts >= 0)
);

CREATE INDEX `IX_cs_realtime_outbox_published_at_due_at_created_at`
ON `cs_realtime_outbox` (`published_at`, `due_at`, `created_at`);
