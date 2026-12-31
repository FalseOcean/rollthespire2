# Como Darv é distribuído entre os atos e escolhe as relíquias

Na versão 0.115.0 do jogo base, Darv é o único Ancestral compartilhado entre atos. Ele pode aparecer no Ato 2 ou no Ato 3. **Ser designado para um ato só faz dele um dos candidatos daquele ato. O encontro ainda depende de um sorteio.** As probabilidades abaixo consideram o jogo base com tudo desbloqueado. Veja [[default-environment]].

## Depois da distribuição, ainda falta sortear o Ancestral

Ao gerar o mundo, o jogo processa os Atos 2 e 3 em ordem. Primeiro decide se Darv vai concorrer no Ato 2. Se não for, decide se vai concorrer no Ato 3. Assim que Darv é designado para um ato, sai do grupo compartilhado e não pode mais entrar em atos posteriores.

| Resultado | Chance de entrar no sorteio | Chance final de encontro |
| --- | --- | --- |
| Ato 2 | 1/2 | Cerca de 1/8 |
| Ato 3 | 1/4 | Cerca de 1/16 |
| Nenhum dos dois | 1/4 | — |

Por exemplo, se entrar no Ato 2, Darv se junta a Orobas, Pael e Tezcatara. Só então o jogo sorteia, entre os quatro, quem você vai encontrar.

## Relíquias disponíveis nos dois atos

Os dois atos têm sete candidatas básicas em comum.

- {{relic:ASTROLABE}}
- {{relic:BLACK_STAR}}
- {{relic:CALLING_BELL}}
- {{relic:EMPTY_CAGE}}
- {{relic:PANDORAS_BOX}}
- {{relic:RUNIC_PYRAMID}}
- {{relic:SNECKO_EYE}}

A relíquia {{relic:PANDORAS_BOX}} fica indisponível quando um modificador de partida esvazia o baralho do jogador.

No Ato 2, entram também {{relic:ECTOPLASM}}, {{relic:SOZU}}, {{relic:PHILOSOPHERS_STONE}} e {{relic:VELVET_CHOKER}}, o que costuma dar **11 candidatas ao sorteio normal**. No Ato 3, saem {{relic:ECTOPLASM}} e {{relic:SOZU}}, mas continuam {{relic:PHILOSOPHERS_STONE}} e {{relic:VELVET_CHOKER}}. Geralmente sobram **9 candidatas**.

## O embaralhamento e a possibilidade de sair {{relic:DUSTY_TOME}}

Primeiro o jogo escolhe uma relíquia de cada grupo de candidatas e depois embaralha as escolhidas. No jogo base, cada grupo tem uma única relíquia. Mesmo assim, o sorteio acontece e faz avançar a sequência aleatória do evento de Darv. A previsão precisa reproduzir essas chamadas.

Em seguida, há duas possibilidades igualmente prováveis. O jogo pode **manter as três primeiras** ou **manter as duas primeiras e colocar {{relic:DUSTY_TOME}} na terceira posição**. Como {{relic:DUSTY_TOME}} fica de fora do embaralhamento normal, sua chance de aparecer é de **1/2**. Pode sair junto com duas relíquias específicas do sorteio normal, mas não sobra espaço para uma terceira.

Com n candidatas válidas no sorteio normal, a chance de uma delas aparecer é a média dos dois casos, **(3/n + 2/n) ÷ 2 = 5/(2n)**. Nas condições padrão, isso dá cerca de **22,7%** no Ato 2 e **27,8%** no Ato 3. Se alguma candidata sair, como {{relic:PANDORAS_BOX}}, é preciso refazer a conta.

## O que o RT2 consegue verificar

No RT2 você pode escolher em que ato quer encontrar Darv e exigir uma ou várias relíquias na mesma oferta. Quando {{relic:DUSTY_TOME}} aparece nas opções, o jogo também prepara seu conteúdo usando o gerador aleatório de recompensas do jogador atual (Rewards RNG) e as cartas Ancestrais válidas. **Buscar uma oferta com o tomo é diferente de buscar as cartas dentro dele.** Veja os princípios de aleatoriedade em [[why-predictable]] e a diferença entre identidade, requisitos e opções em [[ancient]].

Se escolher {{relic:ASTROLABE}} ou {{relic:PANDORAS_BOX}}, você também pode especificar o resultado das transformações. Veja como as cartas escolhidas, a quantidade e as transformações anteriores influenciam o resultado em [[transform|Combinações de transformações]].
