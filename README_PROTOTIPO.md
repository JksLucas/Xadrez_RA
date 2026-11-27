# Xadrez AR - protótipo

## Menu e partida

A cena abre com um menu de início. Há controles para continuar, começar uma partida nova, reiniciar, desistir e reivindicar empate quando elegível. O tabuleiro mostra o lance possível em verde, a captura em vermelho e o rei em xeque com destaque vermelho.

## Regras e empates

O protótipo valida movimentos legais, xeque, xeque-mate, afogamento, roque, en passant e as quatro escolhas de promoção. Registra posições incluindo lado a jogar, direitos de roque e possibilidade legal de en passant.

A repetição tripla e a regra dos 50 lances ficam disponíveis para reivindicação. A repetição quíntupla e os 75 lances produzem empate automático. Também há empate automático nos casos básicos de material insuficiente reconhecidos pelo motor.

## Sala na rede local

No menu, **Criar sala na rede Wi-Fi** inicia uma sala TCP na porta `47822`, mostra o IPv4 do anfitrião e gera um QR `XARLAN` com os dados do convite. O outro aparelho escolhe **Entrar em sala LAN** e informa o IPv4 ou cola o convite. Os dois aparelhos precisam estar na mesma rede e permitir a conexão pela porta indicada. O anfitrião joga de brancas; o convidado, de pretas. O anfitrião valida os lances e transmite o estado aceito, incluindo promoção, reinício, desistência e reivindicação de empate.

O QR é gerado dentro do app, mas o app ainda não abre a câmera para escaneá-lo automaticamente; por enquanto o IPv4 pode ser digitado ou o convite pode ser colado. A rede local pode bloquear conexões entre clientes dependendo do roteador ou das permissões do firewall.

## Realidade aumentada

A Aula 07 usa RA sem marcador. A próxima etapa no Unity deve usar AR Foundation e Google ARCore, com `AR Session`, `XR Origin`, detecção de planos horizontais e raycast de tela para posicionar o tabuleiro em uma mesa. O tabuleiro então deve permanecer ancorado ao plano enquanto a câmera se move.

Os pacotes de AR ainda não estão no `manifest.json`; o tabuleiro atual continua em uma cena 3D comum, embora a partida possa ser sincronizada na rede local. A AR Foundation fornece a camada comum de RA e o ARCore XR Plugin fornece o suporte ao Android, conforme a [documentação do Unity](https://docs.unity3d.com/Packages/com.unity.xr.arfoundation@6.0/manual/index.html) e do [ARCore XR Plugin](https://docs.unity3d.com/Packages/com.unity.xr.arcore@6.0/manual/index.html).

