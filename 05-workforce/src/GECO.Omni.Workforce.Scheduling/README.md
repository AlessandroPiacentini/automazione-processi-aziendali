# Workforce.Scheduling

Decide su quale macchina gira un compito.

- [PlacementPlanner.cs](PlacementPlanner.cs): esclude i nodi non adatti, poi sceglie per preferenza e carico.
- [TaskScheduler.cs](TaskScheduler.cs): coda, tempo massimo di attesa (2 ore se non indicato), nuova assegnazione se un nodo cade.
- [LeaseTable.cs](LeaseTable.cs): una sola sessione alla volta sul browser di un nodo.
- [NodeRegistry.cs](NodeRegistry.cs), [NodeKeyStore.cs](NodeKeyStore.cs): stato dei nodi e chiavi; della chiave si conserva solo l'hash.
- [WakeOnLan.cs](WakeOnLan.cs): pacchetto per accendere una macchina spenta.

I nodi remoti sono coperti dai test, non da un uso reale.
