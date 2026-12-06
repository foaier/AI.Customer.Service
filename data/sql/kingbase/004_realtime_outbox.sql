BEGIN;

CREATE TABLE cs_realtime_outbox (
    id character varying(128) NOT NULL,
    event_type character varying(128) NOT NULL,
    conversation_id character varying(128),
    assistant_config_id character varying(128),
    created_at timestamp without time zone NOT NULL,
    due_at timestamp without time zone NOT NULL,
    lease_id character varying(128),
    lease_until timestamp without time zone,
    attempts integer NOT NULL,
    published_at timestamp without time zone,
    last_failure character varying(128),
    version bigint NOT NULL,
    CONSTRAINT "PK_cs_realtime_outbox" PRIMARY KEY (id),
    CONSTRAINT ck_cs_realtime_outbox_scope CHECK (id <> '' AND version >= 1),
    CONSTRAINT ck_realtime_outbox_attempts CHECK (attempts >= 0)
);

CREATE INDEX "IX_cs_realtime_outbox_published_at_due_at_created_at"
ON cs_realtime_outbox (published_at, due_at, created_at);

COMMIT;
