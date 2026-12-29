using System.Runtime.CompilerServices;
using GECO.Omni.Core;

// Il resolver dei client LLM è passato in GECO.Omni.Abstractions (namespace invariato): chi lo usa solo per risolvere un provider
// (Routing, Judge.Diagnosis) non deve dipendere dal Core; chi ha compilato contro Core continua a funzionare.
[assembly: TypeForwardedTo(typeof(IAiResponsesClientResolver))]
