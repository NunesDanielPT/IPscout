<p align="center"><img src="assets/logo.png" width="128" alt="IPscout"></p>

<h1 align="center">IPscout</h1>
<p align="center"><b>Encontra e liga-te a qualquer equipamento de rede</b> · <i>Find and connect to any network device</i></p>

---

## 🇵🇹 Português

O **IPscout** é uma app para Windows feita para técnicos de audiovisuais. Descobre o IP de câmaras PTZ, mesas de realização, mesas de som, projetores, processadores LED e outros equipamentos, mesmo quando o IP que te deram está errado ou o equipamento está noutra rede. Depois liga o PC à rede de cada um **sem mexer nos equipamentos**, e desfaz tudo com um clique.

### O que faz
- **Escolha da placa de trabalho**: usas uma placa para a internet (DHCP) e outra para os equipamentos? Escolhes a dos equipamentos. A da internet fica **protegida** automaticamente.
- **Descoberta de equipamentos**:
  - *Escuta passiva* (com o [Npcap](https://npcap.com/#download)): ouve ARP, DHCP, mDNS, LLDP no cabo e encontra equipamentos **em qualquer rede**. Basta ligar o equipamento e ele aparece.
  - *ONVIF, mDNS/Bonjour (NDI, Dante, Blackmagic), UPnP*: os equipamentos dizem o nome e o modelo.
  - *Varrimento ARP* das redes do PC (encontra equipamentos com o ping bloqueado).
  - *Modo caça*: procura nas redes de fábrica mais comuns (ex.: ATEM `192.168.10.240`, PTZ `192.168.100.88`) e no fim deixa a placa como estava.
  - Fabricante pelo endereço MAC (lista oficial do IEEE) e tipo de equipamento (câmara, áudio, vídeo, projetor…).
- **Ligar a uma rede com um clique**: escolhe um IP livre na rede do equipamento e acrescenta-o à placa. O PC fica com vários IPs e fala com todas as redes ao mesmo tempo (ex.: `192.168.7.x` e `192.100.1.x`).
- **PC como ponte** entre redes (encaminhamento IP), para equipamentos de redes diferentes falarem entre si.
- **Perfis** por evento ou local.
- **Restaurar original**: antes da primeira alteração, a configuração da placa fica gravada em disco. O Restaurar repõe tudo (DHCP/IP fixo, gateway, DNS, ponte), mesmo que a app ou o PC tenham desligado a meio.
- Tutorial inicial, **português e inglês**, novidades da versão e atualizações automáticas.

### Instalar
1. Descarrega o `IPscout-Setup-x.y.z.exe` em [Releases](https://github.com/NunesDanielPT/ipscout/releases) (ou instala pelo **ShowKit**).
2. (Recomendado) Instala o **[Npcap](https://npcap.com/#download)** para a escuta passiva, com as opções por defeito.
3. Abre o IPscout. Pede permissões de administrador porque altera a configuração de rede.

### Como usar (resumo)
1. Liga a placa de trabalho ao switch dos equipamentos e escolhe-a no topo da janela.
2. Carrega em **Procurar** (F5). Se faltar algum equipamento, reinicia-o (com a escuta passiva ligada) ou usa o **Modo caça**.
3. Nos equipamentos com a bola laranja (noutra rede), carrega em **Ligar a esta rede**.
4. No fim, **Restaurar original**, ou deixa o IPscout perguntar ao sair.

---

## 🇬🇧 English

**IPscout** is a Windows app for AV technicians. It finds the IP of PTZ cameras, video switchers, audio consoles, projectors, LED processors and other devices, even when the IP you were given is wrong or the device is on another network. It then joins your PC to each one's network **without touching the devices**, and undoes everything in one click.

**Features:** work adapter picker with automatic protection of the internet adapter · passive discovery with Npcap (ARP, DHCP, mDNS, LLDP) on any network · ONVIF, mDNS/Bonjour (NDI, Dante, Blackmagic), UPnP · ARP scan · hunt mode over common factory networks · vendor lookup by MAC (IEEE) · join a network in one click (several IPs on one adapter) · PC as a bridge (IP forwarding) · per-event profiles · **Restore original**, saved to disk before any change · getting started tutorial · Portuguese and English · automatic updates.

**Install:** download `IPscout-Setup-x.y.z.exe` from [Releases](https://github.com/NunesDanielPT/ipscout/releases) (or through **ShowKit**), and optionally install [Npcap](https://npcap.com/#download) for passive listening.

---

## Desenvolvimento / Development

- C# / .NET 8 / WPF. `src/IPscout.Core` (lógica, testável em qualquer sistema), `src/IPscout` (app Windows), `tests/IPscout.Tests`.
- Testes: `dotnet run --project tests/IPscout.Tests`
- Modo de demonstração (dados fictícios, não mexe na rede): `IPscout.exe --demo`
- Cada push para `main` compila, testa, gera capturas de ecrã (ramo `ci-preview`), cria o instalador e publica uma Release `v1.0.N`.

Criado por **Daniel Nunes** · parte do **ShowKit** · [github.com/NunesDanielPT](https://github.com/NunesDanielPT)
