# Perguntas frequentes e como investigar diferenças nos resultados

## Por que a mesma semente pode dar resultados diferentes?

Confira primeiro a versão do jogo, o personagem e os desbloqueios. No multijogador, confira também a posição de cada jogador. Durante a partida, veja quais sequências aleatórias já avançaram, o que sobrou entre os candidatos e quais escolhas relevantes você fez. Veja [[why-predictable|Como funciona a previsão]].

## Até onde consigo reproduzir um resultado confirmado?

A confirmação vale para as condições da consulta. Por exemplo, se você buscou os Dados de Neow e certas cartas, a ordem de coleta e as escolhas de cartas registradas no resultado são os passos que permitem satisfazer essas condições no mesmo início. Se você pular a verificação final ou se o modelo não conseguir chegar a uma conclusão, a candidata fica sem confirmação. Os favoritos registram esse estado. Veja [[default-environment|Ambiente padrão]].

## Filtrei um evento. Por que ele não apareceu na interrogação?

A fila mostra a ordem dos candidatos depois de aplicar as condições conhecidas. Ao entrar numa interrogação, primeiro o jogo determina o tipo de sala. Se sair uma sala de evento, ainda é preciso ver quais candidatos atendem aos requisitos naquele momento e quais você já encontrou. Veja [[event-appearance|Aparecimento de eventos]].

## Combates consecutivos exigem que eu lute sem parar?

O que importa é poder dar continuidade à sequência e às regras de recompensas. Se entre duas lutas você só descansar numa fogueira, o cálculo pode continuar. Se um evento no caminho gerar uma recompensa com cartas para escolher, a posição da sequência aleatória do próximo combate já pode mudar. Veja [[combat|Recompensas de combate]] e [[combat-neow|Como a escolha inicial afeta as recompensas]].

## As cartas incolores e as relíquias exclusivas de loja mudam juntas?

Cada uma segue seu próprio andamento. As cartas incolores usam a sequência aleatória das lojas. As relíquias exclusivas saem da reserva correspondente. Quando o mercador falso define os preços, a sequência das lojas avança. A posição da relíquia exclusiva daquela loja normal só é usada quando o jogo gera o estoque dela. Veja [[shop-stability|Estado das lojas]] e [[relic-shop-consumption|Reservas de relíquias das lojas]].

## Posso transformar outra carta num evento?

Para reproduzir a carta que encontrou na busca, guarde a carta inicial prevista nas condições e escolha a opção e a carta de origem correspondentes no evento. Se usar uma carta recém-adquirida, em alguns casos muda até o conjunto de resultados possíveis. Veja [[event-transform-results|Transformações em eventos]] e [[transform|Combinações de transformações]].

## No multijogador, faz diferença mudar de posição ou trocar a ordem de coleta?

Mudar de posição altera o ponto de partida das suas sequências aleatórias. Se dois jogadores escolherem os Dados de Neow, cada um pode pegar suas relíquias por conta própria. É a ordem em que você pega as suas duas relíquias que pode mudar o resultado da seguinte. Já o que a equipe compartilha, como a reserva de relíquias de baús, também depende do que todos pegaram até ali. Veja [[multiplayer|Início no multijogador]] e [[multiplayer-shared|Condições compartilhadas]].

## Ainda posso usar o RT2 com desbloqueios, versão ou mods diferentes?

Configure a consulta de acordo com seus desbloqueios e descobertas reais. Os resultados afetados por uma versão ou um mod dependem de qual parte da mecânica usada na consulta mudou. Veja [[default-environment|Ambiente padrão]] e [[mods|Mods]].

## Se o alvo não aparece na Esfera de Cristal, quer dizer que é impossível pegá-lo?

Primeiro veja se o cálculo terminou. Se estiver pausado, você pode retomá-lo. Trocar de alvo também inicia uma nova verificação. Veja [[crystal-assistant|Assistente da Esfera de Cristal]].

## Quando posso relatar um problema no programa?

Pode relatar travamentos, problemas de interface, de busca de sementes ou diferenças entre a previsão e a partida. Use a opção “Feedback” para exportar o pacote de registros. Se tiver a semente, a configuração e a sequência de ações que realizou, envie tudo junto. Isso facilita localizar em que etapa surgiu o problema.

## O que são as notas do desenvolvedor?

As notas do desenvolvedor acompanham a versão atual do mod. Para consultar todo o histórico, veja as notas de lançamento no Steam e o CHANGELOG do projeto. Para encontrar um artigo sobre uma mecânica do jogo, comece pelo [[reading-guide|Guia de leitura]].
