# Xadrez AR - protótipo

## Menu e partida

A cena abre com um menu de início. Há controles para continuar, começar uma partida nova, reiniciar, desistir e reivindicar empate quando elegível. O tabuleiro mostra o lance possível em verde, a captura em vermelho e o rei em xeque com destaque vermelho.

## Regras e empates

O protótipo valida movimentos legais, xeque, xeque-mate, afogamento, roque, en passant e as quatro escolhas de promoção. Registra posições incluindo lado a jogar, direitos de roque e possibilidade legal de en passant.

A repetição tripla e a regra dos 50 lances ficam disponíveis para reivindicação. A repetição quíntupla e os 75 lances produzem empate automático. Também há empate automático nos casos básicos de material insuficiente reconhecidos pelo motor.

## Sala na rede local

No menu, **Criar sala na rede Wi-Fi** inicia uma sala TCP na porta `47822`, mostra o IPv4 do anfitrião e gera um QR `XARLAN` com os dados do convite. O outro aparelho escolhe **Entrar em sala LAN** e informa o IPv4 ou cola o convite. Os dois aparelhos precisam estar na mesma rede e permitir a conexão pela porta indicada. O anfitrião joga de brancas; o convidado, de pretas. O anfitrião valida os lances e transmite o estado aceito, incluindo promoção, reinício, desistência e reivindicação de empate.

O QR é gerado dentro do app, mas o app ainda não abre a câmera para escaneá-lo automaticamente; por enquanto o IPv4 pode ser digitado ou o convite pode ser colado. A rede local pode bloquear conexões entre clientes dependendo do roteador ou das permissões do firewall.

## Realidade aumentada e Android

O projeto declara AR Foundation e Google ARCore XR Plugin na versão `6.6.2`, correspondente ao Unity Editor `6000.6`. O perfil `Assets/Settings/Build Profiles/Android™.asset` usa a cena global `SampleScene`. Ao abrir o projeto no Editor, o configurador seleciona o perfil Android, define o identificador `com.treezety.xadrezar`, IL2CPP, ARM64, OpenGL ES 3, orientação retrato, associa o loader ARCore ao XR Plug-in Management e adiciona o render feature do fundo da câmera aos renderers URP.

Em Android, a inicialização cria `AR Session`, `XR Origin`, câmera AR e detectores de planos horizontais. Depois de começar ou entrar numa partida, mova o celular para detectar uma mesa e toque nela para ancorar o tabuleiro. Cada aparelho coloca o tabuleiro localmente; os lances são sincronizados pela sala LAN, mas o posicionamento físico não usa âncoras compartilhadas.

O manifesto declara permissão de câmera, suporte obrigatório a ARCore e permissões de rede. O módulo Android Build Support, SDK, NDK e OpenJDK do Unity precisam estar instalados. A documentação do [AR Foundation 6.6](https://docs.unity3d.com/Packages/com.unity.xr.arfoundation@6.6/manual/index.html) e do [ARCore XR Plugin 6.6](https://docs.unity3d.com/Packages/com.unity.xr.arcore@6.6/manual/index.html) lista recursos e compatibilidade dos pacotes.

