-- Esquema da gestão de lançamentos (SDD §8.1).
-- entries: lançamentos imutáveis. outbox_messages: eventos a publicar, gravados na mesma transação do lançamento.

CREATE SCHEMA IF NOT EXISTS management;

CREATE TABLE management.entries (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    public_id   uuid NOT NULL,                      -- UUID v7, exposto na API e no evento
    type        varchar(10) NOT NULL CHECK (type IN ('Credit','Debit')),
    amount      numeric(18,2) NOT NULL CHECK (amount > 0),
    entry_date  date NOT NULL,
    description varchar(200) NULL,
    created_at  timestamptz NOT NULL
);
CREATE UNIQUE INDEX ix_entries_public_id ON management.entries (public_id);
CREATE INDEX ix_entries_entry_date_id ON management.entries (entry_date, id);

CREATE TABLE management.outbox_messages (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    message_id      uuid NOT NULL,                  -- = EventId = MessageId AMQP
    message_type    varchar(100) NOT NULL,          -- 'entry.recorded.v1'
    payload         jsonb NOT NULL,
    correlation_id  varchar(64) NULL,
    occurred_at     timestamptz NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    published_at    timestamptz NULL,
    attempts        int NOT NULL DEFAULT 0,
    last_error      varchar(1000) NULL,
    locked_until    timestamptz NULL
);
CREATE UNIQUE INDEX ix_outbox_message_id ON management.outbox_messages (message_id);
CREATE INDEX ix_outbox_pending ON management.outbox_messages (id) WHERE published_at IS NULL;
