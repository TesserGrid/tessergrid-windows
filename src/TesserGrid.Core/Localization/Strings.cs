using System.Globalization;

namespace TesserGrid.Core.Localization;

/// <summary>
/// Built-in localization catalog (`en` + `pt-BR`) honoring <see cref="CultureInfo.CurrentUICulture"/>.
/// </summary>
public static class TesserGridStrings
{
    private static string? _cultureOverride;

    private static readonly Dictionary<string, string> PtBr = new(StringComparer.Ordinal)
    {
        ["General"] = "Geral",
        ["Shortcuts"] = "Atalhos",
        ["Grid & Spacing"] = "Grade e Espaçamento",
        ["Workspaces"] = "Espaços de Trabalho",
        ["App Rules"] = "Regras de Apps",
        ["Excluded Apps"] = "Apps Excluídos",
        ["About"] = "Sobre",

        ["Move Window"] = "Mover Janela",
        ["Focus Window"] = "Focar Janela",
        ["Expand Span"] = "Expandir Área",
        ["Shrink Span"] = "Reduzir Área",
        ["Quick Snap"] = "Encaixe Rápido",
        ["Workspace & Editor"] = "Espaço de Trabalho e Editor",

        ["Move Window Left"] = "Mover Janela para a Esquerda",
        ["Move Window Right"] = "Mover Janela para a Direita",
        ["Move Window Up"] = "Mover Janela para Cima",
        ["Move Window Down"] = "Mover Janela para Baixo",
        ["Move Window to Next Display"] = "Mover Janela para o Próximo Monitor",
        ["Move Window to Previous Display"] = "Mover Janela para o Monitor Anterior",
        ["Move Window to Next Desktop"] = "Mover Janela para a Próxima Área de Trabalho",
        ["Move Window to Previous Desktop"] = "Mover Janela para a Área de Trabalho Anterior",
        ["Focus Left"] = "Focar à Esquerda",
        ["Focus Right"] = "Focar à Direita",
        ["Focus Up"] = "Focar Acima",
        ["Focus Down"] = "Focar Abaixo",
        ["Focus Window Left"] = "Focar Janela à Esquerda",
        ["Focus Window Right"] = "Focar Janela à Direita",
        ["Focus Window Up"] = "Focar Janela Acima",
        ["Focus Window Down"] = "Focar Janela Abaixo",
        ["Swap Window Left"] = "Trocar Janela à Esquerda",
        ["Swap Window Right"] = "Trocar Janela à Direita",
        ["Swap Window Up"] = "Trocar Janela Acima",
        ["Swap Window Down"] = "Trocar Janela Abaixo",
        ["Expand Span Left"] = "Expandir Área à Esquerda",
        ["Expand Span Right"] = "Expandir Área à Direita",
        ["Expand Span Up"] = "Expandir Área Acima",
        ["Expand Span Down"] = "Expandir Área Abaixo",
        ["Shrink Span from Right"] = "Reduzir Área pela Direita",
        ["Shrink Span from Left"] = "Reduzir Área pela Esquerda",
        ["Shrink Span from Bottom"] = "Reduzir Área por Baixo",
        ["Shrink Span from Top"] = "Reduzir Área por Cima",
        ["Snap to Left Half"] = "Encaixar na Metade Esquerda",
        ["Snap to Right Half"] = "Encaixar na Metade Direita",
        ["Snap to Top Half"] = "Encaixar na Metade Superior",
        ["Snap to Bottom Half"] = "Encaixar na Metade Inferior",
        ["Snap to Top-Left Quarter"] = "Encaixar no Quarto Superior Esquerdo",
        ["Snap to Top-Right Quarter"] = "Encaixar no Quarto Superior Direito",
        ["Snap to Bottom-Left Quarter"] = "Encaixar no Quarto Inferior Esquerdo",
        ["Snap to Bottom-Right Quarter"] = "Encaixar no Quarto Inferior Direito",
        ["Center Window"] = "Centralizar Janela",
        ["Quick Snap Overlay"] = "Sobreposição de Encaixe Rápido",
        ["Tile All Open Windows"] = "Organizar Todas as Janelas Abertas",
        ["Tile Windows with Dwindle"] = "Organizar Janelas com Dwindle",
        ["Snap to Full Grid"] = "Encaixar na Grade Inteira",
        ["Undo Last Snap"] = "Desfazer Último Encaixe",
        ["Open Grid Layout Editor"] = "Abrir Editor de Grade",
        ["Cycle Next Grid Layout"] = "Próximo Layout de Grade",
        ["Cycle Previous Grid Layout"] = "Layout de Grade Anterior",
        ["Toggle Lock Grid Layout"] = "Alternar Bloqueio da Grade",
        ["Pause / Resume TesserGrid"] = "Pausar / Retomar TesserGrid",

        ["Pause TesserGrid"] = "Pausar TesserGrid",
        ["Resume TesserGrid"] = "Retomar TesserGrid",
        ["TesserGrid Paused"] = "TesserGrid Pausado",
        ["TesserGrid Resumed"] = "TesserGrid Retomado",
        ["Drag-to-snap, rules, and shortcuts suspended"] = "Arrastar para encaixar, regras e atalhos suspensos",
        ["Window snapping and shortcuts active"] = "Encaixe de janelas e atalhos ativos",
        ["Swap Window"] = "Trocar Janela",
        ["Move to Desktop / Workspace"] = "Mover para Área / Espaço",
        ["Halves & Quarters"] = "Metades e Quartos",
        ["Left Half"] = "Metade Esquerda",
        ["Right Half"] = "Metade Direita",
        ["Top Half"] = "Metade Superior",
        ["Bottom Half"] = "Metade Inferior",
        ["Top-Left Quarter"] = "Quarto Superior Esquerdo",
        ["Top-Right Quarter"] = "Quarto Superior Direito",
        ["Bottom-Left Quarter"] = "Quarto Inferior Esquerdo",
        ["Bottom-Right Quarter"] = "Quarto Inferior Direito",
        ["Restored Window"] = "Janela Restaurada",
        ["Centered Window"] = "Janela Centralizada",
        ["No Adjacent Window"] = "Nenhuma Janela Adjacente",
        ["Tiled 1 Window"] = "1 Janela Organizada",
        ["Tiled {0} Windows"] = "{0} Janelas Organizadas",
        ["Tiled {0} of {1} Windows"] = "{0} de {1} Janelas Organizadas",
        ["Too Many Windows for Dwindle"] = "Janelas Demais para o Dwindle",
        ["No Windows to Tile"] = "Nenhuma Janela para Organizar",
        ["Unable to Focus Window"] = "Não foi possível focar a janela",
        ["Automatically Tile Windows"] = "Organizar Janelas Automaticamente",
        ["Keep the current arrangement until a window opens, closes, minimizes, or returns. Then use the current grid, leaving tiles occupied by app rules alone."] =
            "Mantém a disposição atual até que uma janela seja aberta, fechada, minimizada ou restaurada. Depois, usa a grade atual e preserva os blocos ocupados por regras de apps.",
        ["Grid Layout Locked"] = "Grade Bloqueada",
        ["Grid Layout Unlocked"] = "Grade Desbloqueada",
        ["Dividers protected from accidental resize"] = "Divisórias protegidas contra redimensionamento acidental",
        ["Linked window resizing resumed"] = "Redimensionamento vinculado retomado",
        ["Moved Window"] = "Janela Movida",
        ["Sent to Workspace"] = "Enviado ao Espaço de Trabalho",
        ["Already active"] = "Já ativo",
        ["Already on this Desktop"] = "Já nesta Área de Trabalho",
        ["Quick Snap — Press 1–9, 0, A–Z, Arrows (Shift to span), Enter, or Esc"] =
            "Encaixe Rápido — Pressione 1–9, 0, A–Z, Setas (Shift para expandir), Enter ou Esc",
    };

    public static void SetCultureOverride(string? cultureName) =>
        _cultureOverride = string.IsNullOrWhiteSpace(cultureName) ? null : cultureName.Trim();

    public static bool IsPortuguese()
    {
        var name = _cultureOverride ?? CultureInfo.CurrentUICulture.Name;
        return name.StartsWith("pt", StringComparison.OrdinalIgnoreCase);
    }

    public static string T(string key) =>
        IsPortuguese() && PtBr.TryGetValue(key, out var localized) ? localized : key;

    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(key), args);
}
