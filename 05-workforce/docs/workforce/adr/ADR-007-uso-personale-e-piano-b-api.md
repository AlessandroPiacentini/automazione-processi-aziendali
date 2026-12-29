# ADR-007 — Uso personale con piano Max; piano B su API key

**Stato:** Accettato · **Data:** 16/11/2026

## Contesto
I termini Anthropic consentono l'uso personale di Claude Code e Agent SDK con il piano; prodotti o servizi per terzi devono usare API key. I limiti del piano presuppongono un uso individuale ordinario. La policy è cambiata più volte nel 2026.

## Decisione
Il sistema è per uso esclusivo del CEO (incluso il suo lavoro di consulente). Non viene esposto né rivenduto a terzi; i clienti non interagiscono con gli agenti. Si usa solo il binario ufficiale con login account. Il layer `IAgentRuntime` permette di passare ad autenticazione con API key se l'uso cambiasse.

## Conseguenze
- La policy va riletta periodicamente.
- Budget e ottimizzazione dei consumi sono requisiti di prima classe.
