-- Esquema da consolidação diária (SDD §8.2).
-- daily_balances: uma linha por dia com os totais, atualizada por UPSERT atômico.
-- processed_messages: inbox do consumidor; a PK em message_id e o índice único em entry_id garantem efeito único
-- mesmo com entregas repetidas do broker ou republicação pela Outbox (decisão D7).

CREATE SCHEMA IF NOT EXISTS consolidation;

CREATE TABLE consolidation.daily_balances (
    entry_date     date PRIMARY KEY,
    total_credits  numeric(20,2) NOT NULL DEFAULT 0 CHECK (total_credits >= 0),
    total_debits   numeric(20,2) NOT NULL DEFAULT 0 CHECK (total_debits >= 0),
    entries_count  int NOT NULL DEFAULT 0 CHECK (entries_count >= 0),
    created_at     timestamptz NOT NULL DEFAULT now(),
    updated_at     timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE consolidation.processed_messages (
    message_id   uuid PRIMARY KEY,                  -- = EventId = MessageId AMQP
    entry_id     uuid NOT NULL,
    entry_date   date NOT NULL,
    processed_at timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX ix_processed_messages_entry_id ON consolidation.processed_messages (entry_id);
