using YamlDotNet.RepresentationModel;

namespace GECO.Omni.Istruttoria.Core.Definizioni;

/// <summary>
/// Naviga un albero YAML già parsato (<see cref="YamlMappingNode"/>) per ricavare riga/colonna di un
/// nodo, dato un percorso di chiavi (<see cref="string"/>) e indici (<see cref="int"/>). Usato da
/// <see cref="DefinizioneValidator"/> per riportare la posizione esatta di ogni errore (spec §3.4) —
/// mai una posizione inventata: se un segmento del percorso non esiste, si ferma al nodo più vicino
/// trovato invece di lanciare.
/// </summary>
internal static class NodoYaml
{
    public static (int Riga, int Colonna) Posizione(YamlMappingNode radice, params object[] percorso)
    {
        YamlNode corrente = radice;
        foreach (var segmento in percorso)
        {
            var successivo = segmento switch
            {
                string chiave => Proprieta(corrente, chiave),
                int indice => Elemento(corrente, indice),
                _ => null,
            };
            if (successivo is null)
                break;
            corrente = successivo;
        }

        return ((int)corrente.Start.Line, (int)corrente.Start.Column);
    }

    private static YamlNode? Proprieta(YamlNode nodo, string chiave) =>
        nodo is YamlMappingNode m && m.Children.TryGetValue(new YamlScalarNode(chiave), out var v) ? v : null;

    private static YamlNode? Elemento(YamlNode nodo, int indice) =>
        nodo is YamlSequenceNode s && indice >= 0 && indice < s.Children.Count ? s.Children[indice] : null;
}
