using System.Runtime.CompilerServices;
using GECO.Omni.Tools.Hil;

// I contratti sono passati in GECO.Omni.Tools.Hil.Abstractions (namespace invariato): chi ha compilato contro Tools.Hil continua a funzionare.
[assembly: TypeForwardedTo(typeof(AgentQuestion))]
[assembly: TypeForwardedTo(typeof(AgentQuestionStatus))]
[assembly: TypeForwardedTo(typeof(IAgentQuestionStore))]
[assembly: TypeForwardedTo(typeof(IHilContextAccessor))]
[assembly: TypeForwardedTo(typeof(HilContext))]
