# Como a escolha de Neow muda as recompensas dos próximos combates?

As recompensas de combate seguem a sequência aleatória de recompensas (Rewards). Não existe uma “semente do primeiro combate” independente do início da partida. E Neow é justamente um dos encontros com boa chance de usar essa sequência antes da primeira luta.

Por exemplo, {{relic-icon:KALEIDOSCOPE}} gera cartas de outros personagens, {{relic-icon:HEFTY_TABLET}} gera uma recompensa de cartas raras e as relíquias {{relic-icon:SMALL_CAPSULE}} e {{relic-icon:LARGE_CAPSULE}} sorteiam a raridade de uma relíquia. Tudo isso pode fazer Rewards avançar antes do combate. Com a mesma semente, uma escolha inicial diferente já pode mudar o ponto de partida da primeira recompensa de combate.

Quero que a busca de combates dê continuidade ao que você pediu para o início da partida. Se você já exigiu pegar {{relic-icon:PRAYER_WHEEL}}, por exemplo, uma pergunta muito mais útil é “Com o Cilindro de Oração, em qual combate normal encontro a carta de que preciso?”. Ele acrescenta uma recompensa de cartas, então o cálculo precisa incluir essa regra. Efeitos como o de {{relic-icon:SILKEN_TRESS}} também mostram por que contar quantos números aleatórios foram usados é insuficiente. Precisamos saber quais regras de recompensa ficaram em vigor depois da escolha inicial.

## Com um início definido, a busca continua a partir dele

As relíquias de Neow e os resultados que você especificar servem de base para as recompensas dos combates seguintes. O consumo de números aleatórios, os efeitos nas recompensas já incluídos no modelo e as ordens de coleta permitidas pelos Dados de Neow precisam pertencer ao mesmo início. Se uma escolha satisfaz as condições iniciais e outra satisfaz as de combate, juntar as duas não confirma a semente.

A regra de que “o RT2 não escolhe resultados extras por você” vale para ações opcionais. Se pedir só uma carta do Caleidoscópio, por exemplo, o RT2 pega essa carta, pula o outro grupo que você deixou em aberto e segue em frente, sem pegar uma carta a mais por conta própria. **As consequências inevitáveis de uma escolha que você já declarou são outra história.** Efeitos automáticos de uma relíquia e mudanças nas recompensas continuam valendo mesmo que você não escreva uma condição à parte. Veja os efeitos imediatos que o modelo já cobre em [[neow-capsule]]. Se algum efeito relevante ainda não puder ser confirmado, a incerteza permanece e suas exigências continuam as mesmas. Veja exemplos em [[neow-bones-curse]].

## E se eu não escolher nada para Neow?

Por padrão, a busca só considera opções reais de Neow que deixam as recompensas pós-combate intactas. A verificação final confere as opções que a semente realmente oferece. Uma escolha neutra preserva tanto os números aleatórios de recompensas quanto as regras que as geram. O Cilindro de Oração, por exemplo, muda as recompensas de cartas depois do combate.

Antes eu só pretendia dar suporte a esse tipo de início. Depois mudei de ideia. Às vezes, tudo o que importa para o jogador é conseguir a carta desejada depois do combate. Quanto à escolha inicial, basta seguir o que aparecer no resultado.

Se você topa escolher o início em função do alvo, ative “Aceitar qualquer caminho inicial jogável” na página de busca das configurações do RT2. A verificação final vai procurar uma rota que atenda a todas as condições ao mesmo tempo, o que pode levar mais tempo. Quando você define o início manualmente, a verificação sempre segue a sua escolha.

Veja os resultados específicos de Neow em [[neow]], as condições de continuidade entre combates em [[combat]] e as relíquias que afetam as recompensas em [[combat-rarity-relics]].
