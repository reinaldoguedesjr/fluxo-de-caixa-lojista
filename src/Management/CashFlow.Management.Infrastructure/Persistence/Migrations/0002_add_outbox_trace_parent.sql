-- Contexto de rastreamento (W3C traceparent) da requisição que gravou o lançamento, para que o span de publicação e o
-- de consumo fiquem no mesmo trace do POST (ADR-0013). Nulo para linhas anteriores a esta migração.

ALTER TABLE management.outbox_messages
    ADD COLUMN trace_parent varchar(64) NULL;
