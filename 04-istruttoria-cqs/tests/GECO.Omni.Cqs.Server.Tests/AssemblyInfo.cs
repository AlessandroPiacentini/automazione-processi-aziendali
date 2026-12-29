using Xunit;

// Più WebApplicationFactory in questo assembly configurano l'host tramite variabili d'ambiente
// (stato globale di processo — Program.cs legge la configurazione prima che WebApplicationFactory possa
// iniettare le proprie sostituzioni, vedi ServerTestFactory) — l'esecuzione parallela di classi di test
// diverse le farebbe correre l'una sull'altra. Un solo thread per l'intero assembly: non un limite di
// prestazioni accettato per pigrizia, l'unica scelta corretta finché quello stato resta globale.
[assembly: CollectionBehavior(MaxParallelThreads = 1)]
