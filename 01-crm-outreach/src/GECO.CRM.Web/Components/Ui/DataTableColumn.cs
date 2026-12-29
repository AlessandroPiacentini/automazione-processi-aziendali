using Microsoft.AspNetCore.Components;

namespace GECO.CRM.Web.Components.Ui;

/// <summary>Definizione di una colonna di <see cref="DataTable{TItem}"/>, costruita in C# dalla pagina chiamante.</summary>
public sealed class DataTableColumn<TItem>
{
    public required string Header { get; init; }
    public required RenderFragment<TItem> Cell { get; init; }

    /// <summary>Chiave passata a OnSort quando l'header è cliccato — null = colonna non ordinabile.</summary>
    public string? SortKey { get; init; }

    public string? HeaderClass { get; init; }
    public string? CellClass { get; init; }
}
