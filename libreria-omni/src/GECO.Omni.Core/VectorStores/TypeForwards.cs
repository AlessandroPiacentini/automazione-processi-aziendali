using System.Runtime.CompilerServices;
using GECO.Omni.Core;

// I due contratti dei vector store sono passati in GECO.Omni.Abstractions (namespace invariato): chi ha compilato contro Core continua a funzionare.
[assembly: TypeForwardedTo(typeof(IVectorStoreContextAccessor))]
[assembly: TypeForwardedTo(typeof(VectorStoreDescriptor))]
