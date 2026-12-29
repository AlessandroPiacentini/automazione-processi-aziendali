namespace GECO.Omni.Cqs;

/// <summary>
/// Un singolo passaggio ispezionabile del calcolo della quota cedibile (netto → rata max →
/// coefficiente → erogabile → tagli), così la UI può mostrarlo passo-passo (§4, §11.2 del
/// documento sorgente: «la macchina calcola e motiva, l'umano approva»).
/// </summary>
/// <param name="Nome">Nome breve del passaggio (es. <c>"Rata massima (1/5 del netto)"</c>).</param>
/// <param name="Descrizione">Spiegazione leggibile di cosa è successo in questo passaggio.</param>
/// <param name="Valore">Valore risultante dopo questo passaggio.</param>
public sealed record PassaggioCalcolo(
    string Nome,
    string Descrizione,
    decimal Valore);
