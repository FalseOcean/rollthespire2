# O que cada loja vai vender?

A busca de lojas permite especificar relíquias, cartas incolores e poções. Sempre há uma carta incolor incomum e uma rara. A relíquia exclusiva de loja sai de sua própria reserva. As cartas do personagem também usam `Shops`, mas as recompensas de cartas geradas nos combates anteriores mudam o ajuste de raridade e, com ele, as cartas na prateleira. Por isso, por enquanto deixei de fora o filtro de cartas específicas do personagem.

## A ordem das lojas depende das visitas

A numeração segue **a ordem em que você de fato entra nas lojas normais**. Uma loja pela qual você passou sem entrar não conta. Se encontrar o que busca na segunda loja, ainda precisa de uma rota que permita entrar em duas lojas. No multijogador, cada jogador tem o próprio estado de estoque.

- Para as relíquias que não são exclusivas, a busca considera os espaços da esquerda e do meio das primeiras 1 a 3 lojas. Todos os alvos precisam aparecer, mas podem estar em lojas diferentes e em qualquer um dos dois espaços.
- Para a exclusiva do terceiro espaço e as duas cartas incolores, você pode especificar o número da visita ou só exigir que apareçam dentro do intervalo. Configure cada item em separado, até a quinta loja.
- As poções são filtradas por jogador e por visita, três por loja.

A análise de sementes começa na primeira loja. Durante a partida, a previsão começa na próxima loja ainda não gerada. Em ambos os casos, você pode consultar o estoque inicial de cinco lojas. O subtotal soma os preços antes dos descontos. A busca confirma que o produto estará à venda. Poder comprá-lo depende de quanto ouro você terá ao entrar.

Cada loja continua do ponto em que Shops parou **depois de gerar o estoque completo** da anterior. Os preços do mercador falso e a reposição do Caixeiro podem adiantar essa sequência em alguns passos. Veja [[shop-stability]]. Para saber como as relíquias saem das reservas, veja [[relic-shop-consumption]].
