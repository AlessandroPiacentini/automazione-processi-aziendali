// Rende visibile all'esterno il tipo `Program` generato dalle top-level statement di `Program.cs` —
// richiesto da `Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>` (P4,
// `ORDINE-LAVORO-demo-registrabile.md`): quel tipo è `internal` per default e vive nel namespace
// globale (le top-level statement generano sempre `Program` lì, mai nel `RootNamespace` del
// progetto — per questo qui NON c'è una dichiarazione `namespace`, altrimenti sarebbe un tipo
// diverso, non un partial dello stesso). Questa dichiarazione lo rende `public` senza toccare
// `Program.cs`.
public partial class Program;
