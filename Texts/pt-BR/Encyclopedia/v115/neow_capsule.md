# Conteúdo das cápsulas, reservas de relíquias e ordem de coleta

A {{relic-icon:SMALL_CAPSULE}} oferece uma recompensa de relíquia. A {{relic-icon:LARGE_CAPSULE}} dá duas relíquias diretamente, uma após a outra, e depois acrescenta um Golpe básico e uma Defesa básica do seu personagem. Ambas podem vir diretamente de Neow ou dos {{relic:NEOWS_BONES}}.

## Como o jogo gera o conteúdo

O jogo usa o **Rewards RNG** do jogador para decidir a raridade da relíquia. Depois tira uma relíquia válida do começo da reserva atual daquela raridade. As chances normais são de **50%** para comum, **33%** para incomum e **17%** para rara. Se o conjunto acabar ou se as candidatas forem inválidas, entram em jogo outras regras da reserva de relíquias. Veja os princípios de aleatoriedade em [[why-predictable]].

Pegar uma cápsula consome relíquias da reserva. A reserva inicial na análise de sementes mostra a ordem anterior à coleta. Ao filtrar a sequência pessoal de relíquias, se você especificou a cápsula diretamente, o cálculo desconta as relíquias que você informou nas condições. Se deixou em aberto qual relíquia dos Dados de Neow vai acompanhar o Cataplasma de Ervas e a verificação escolheu uma cápsula, o cálculo prossegue com as relíquias que você de fato obteve naquele início. Veja [[relics|Sequências de relíquias]].

## A ordem das relíquias dos Dados de Neow

Imagine que os dados ofereçam **{{relic:KALEIDOSCOPE}} + uma cápsula**. Se pegar {{relic:KALEIDOSCOPE}} primeiro, o jogo usa Rewards RNG para gerar as cartas e sorteia a raridade da cápsula a partir do novo ponto da sequência. Na ordem inversa, a relíquia da cápsula vem primeiro. Por isso, as duas ordens podem dar conteúdos diferentes.

A ordem importa quando o primeiro efeito muda o estado aleatório, a reserva de relíquias ou o baralho que o segundo vai consultar. Nem todo uso de números aleatórios muda o resultado de uma cápsula.

## Premissas de coleta e efeitos seguintes

O RT2 pode buscar relíquias específicas nas cápsulas oferecidas diretamente ou pelos Dados de Neow, respeitando a ordem de coleta correspondente. **No jogo, você pode pular a recompensa da {{relic:SMALL_CAPSULE}}. O filtro de conteúdo pressupõe que você vai pegá-la.** A {{relic:LARGE_CAPSULE}} dá as duas relíquias diretamente. As cartas básicas só entram depois que os efeitos das duas terminam.

Os efeitos automáticos ao pegar uma relíquia também podem afetar as recompensas seguintes. As relíquias {{relic-icon:WHETSTONE}} e {{relic-icon:WAR_PAINT}} aprimoram cartas. Se estiver filtrando a maldição final dos Dados de Neow, especifique quais relíquias vai pegar. Veja [[neow-bones-curse]] e [[combat-rarity-relics]].
