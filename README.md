# Xadrez AR

Protótipo de xadrez em 3D feito com Unity, com partidas locais, modo multijogador pela rede Wi-Fi e posicionamento do tabuleiro em realidade aumentada (AR) em dispositivos Android compatíveis.

## Recursos

- Partida local para dois jogadores no mesmo dispositivo.
- Movimentos legais de xadrez, incluindo roque, en passant e promoção para dama, torre, bispo ou cavalo.
- Detecção de xeque, xeque-mate e afogamento.
- Empates por repetição de posição, regra dos 50/75 lances e material insuficiente, conforme as regras implementadas no protótipo.
- Destaque visual para movimentos possíveis, capturas e rei em xeque.
- Partidas entre dois dispositivos na mesma rede local, com descoberta de salas e convite por endereço IP ou QR code.
- Modo AR no Android: detecta superfícies horizontais para posicionar o tabuleiro em uma mesa.
- Modo 3D sem AR para execução no Editor e em plataformas sem suporte à inicialização do ARCore.

## Tecnologias

- Unity `6000.6.0f1`
- C#
- Universal Render Pipeline (URP)
- AR Foundation `6.6.2`
- Google ARCore XR Plugin `6.6.2`

## Como abrir o projeto

1. Instale o Unity Hub e o Unity Editor `6000.6.0f1`.
2. No Unity Hub, escolha **Add/Open project** e selecione a pasta raiz deste repositório — a pasta que contém `Assets`, `Packages` e `ProjectSettings`.
3. Aguarde o Unity resolver e importar os pacotes do projeto.
4. Abra a cena `Assets/Scenes/SampleScene.unity` e execute o projeto pelo Editor.

O protótipo também cria seus elementos de jogo ao iniciar, sem exigir que a cena contenha objetos previamente configurados.

## Gerar uma versão Android

O projeto usa ARCore e está configurado para Android. No Unity Hub, instale o módulo **Android Build Support**, incluindo Android SDK & NDK Tools e OpenJDK.

1. Abra o projeto no Editor Unity `6000.6.0f1`.
2. Selecione o perfil de build Android nas configurações de build.
3. Gere o APK pelo fluxo de build do Unity.
4. Instale em um dispositivo Android compatível com ARCore e conceda permissão para usar a câmera.

No primeiro uso do modo AR, mova o dispositivo para que o app detecte uma superfície horizontal e toque na mesa para posicionar o tabuleiro.

## Jogar pela rede local

1. Conecte os dois dispositivos à mesma rede Wi-Fi.
2. Em um dispositivo, escolha **Criar sala na rede Wi-Fi**.
3. No outro, escolha **Entrar em sala LAN** e selecione a sala encontrada ou informe o endereço IPv4 do anfitrião. Também é possível colar os dados do convite.
4. O anfitrião joga com as peças brancas; o convidado, com as pretas.

A comunicação usa TCP na porta `47822` e a descoberta de salas usa UDP na porta `47823`. O firewall e as configurações do roteador precisam permitir a comunicação entre os dispositivos. O QR code do convite é exibido pelo app, mas a leitura automática do QR pela câmera ainda não está implementada: use a descoberta da sala, digite o endereço IP ou cole o convite.

No modo AR, cada dispositivo posiciona o próprio tabuleiro. O posicionamento físico não é compartilhado; os lances da partida são sincronizados pela rede local.

## Estrutura relevante

```text
Assets/Scripts/ChessPrototype.cs      # Regras, interface e apresentação do jogo
Assets/Scripts/LanChessTransport.cs   # Comunicação e descoberta de salas na rede local
Assets/Scenes/SampleScene.unity       # Cena principal
Packages/manifest.json               # Pacotes e dependências do Unity
ProjectSettings/                     # Configurações do projeto e de build
README_PROTOTIPO.md                  # Notas do protótipo
```

## Estado do projeto

Este repositório contém um protótipo. A conexão entre jogadores depende da rede local, e o tabuleiro em AR é ancorado separadamente em cada aparelho. Consulte [`README_PROTOTIPO.md`](README_PROTOTIPO.md) para notas adicionais de implementação.

## Autores

- [JksLucas](https://github.com/JksLucas) — Lucas Bernardes da Rocha
- [brugnoloJoao](https://github.com/brugnoloJoao) — João Pedro Alves Brugnolo

## Licença

Este projeto está sob a licença MIT. Consulte o arquivo [`LICENSE`](LICENSE) para ver os termos.


