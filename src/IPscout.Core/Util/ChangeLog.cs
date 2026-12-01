namespace IPscout.Core.Util;

/// <summary>Novidades de cada versão (mostradas em "O que há de novo"). A mais recente primeiro.</summary>
public static class ChangeLog
{
    public sealed record Entry(string Version, string Date, string[] Pt, string[] En);

    public static readonly Entry[] Entries =
    {
        new("1.0", "2026-12",
            new[]
            {
                "Primeira versão do IPscout.",
                "Escolha da placa de trabalho; a placa da internet fica protegida automaticamente.",
                "Descoberta de equipamentos: escuta passiva (Npcap), ONVIF, mDNS/Bonjour (NDI, Dante, Blackmagic), UPnP e varrimento ARP.",
                "Modo caça: procura nas redes de fábrica mais comuns (ATEM, PTZ, etc.) sem mexer nos equipamentos.",
                "Ligar a uma rede com um clique: escolhe um IP livre e acrescenta-o à placa.",
                "PC como ponte entre redes (encaminhamento IP).",
                "Perfis por evento e Restaurar: tudo volta exatamente como estava, mesmo depois de a app fechar a meio.",
                "Fabricante pelo MAC (lista IEEE), tutorial inicial, português e inglês, atualizações automáticas.",
            },
            new[]
            {
                "First release of IPscout.",
                "Pick the work network adapter; the internet adapter is protected automatically.",
                "Device discovery: passive listening (Npcap), ONVIF, mDNS/Bonjour (NDI, Dante, Blackmagic), UPnP and ARP scan.",
                "Hunt mode: searches the most common factory networks (ATEM, PTZ, etc.) without touching the devices.",
                "Join a network in one click: picks a free IP and adds it to the adapter.",
                "PC as a bridge between networks (IP forwarding).",
                "Per-event profiles and Restore: everything goes back exactly as it was, even if the app closed unexpectedly.",
                "Vendor from MAC (IEEE list), first-run tutorial, Portuguese and English, automatic updates.",
            }),
    };
}
