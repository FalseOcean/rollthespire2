# Quais resultados das lojas mudam com mais facilidade?

Em geral, é mais fácil prever a sequência Shops pelo número de lojas visitadas do que fazer o mesmo com Rewards. Mas o jogo também usa Shops fora da geração de estoque inicial das lojas normais. Por isso, quando digo que dá para prever as cartas incolores com estabilidade, há uma condição. Nada pode adiantar Shops entre essas visitas.

## Antes de vender qualquer coisa, o mercador falso já calculou os preços

O evento do mercador falso usa a própria sequência aleatória para escolher as seis relíquias falsas do conjunto de imitações. Ele deixa intacta a reserva de relíquias de loja do jogador. Mas, ao gerar esses itens, usa a sequência Shops do jogador para determinar a variação de preço de cada um.

Por isso, depois de encontrar o mercador falso, mesmo sem comprar nada, a próxima loja normal pode ler números aleatórios de outra posição e mudar as cartas incolores previstas. Gerar os seis itens é a parte fácil. A dificuldade está em saber com certeza se o mercador vai aparecer na rota que você realmente escolheu. Hoje, a busca de lojas não reconstitui esse histórico para cada semente.

## A reposição do Caixeiro faz Shops avançar

Com {{relic-icon:THE_COURIER}}, a loja repõe os produtos que você compra. O desconto em si dispensa números aleatórios, mas o jogo ainda precisa gerar o novo item ou seu preço. Mesmo que você compre outra coisa que não seja uma carta incolor, a reposição adianta Shops e afeta as cartas incolores das próximas lojas.

Aqui vale distinguir “repor uma relíquia” de “repor com outra exclusiva de loja”. Depois de comprar a exclusiva, o espaço pode receber outra relíquia. O jogo sorteia de novo entre comum, incomum e rara. **A raridade exclusiva de loja fica fora desse sorteio.** Por isso, mesmo com o Caixeiro, comprar várias vezes na mesma loja não faz aparecerem as próximas exclusivas da fila.

O mercador falso não usa a reserva de exclusivas de loja e a reposição do Caixeiro também não. Mesmo com esses dois efeitos, a exclusiva inicial de cada loja normal continua correspondendo à ordem das visitas. Para outras mecânicas que removem relíquias diretamente ou mudam quais podem ser vendidas, veja [[relic-shop-consumption]]. Para a reserva compartilhada dos baús, veja [[relic-chests]].

## A premissa que adotei para a busca

Para incluir o mercador falso e as reposições, ainda precisaríamos saber se o evento aconteceu de fato, se você conseguiu o Caixeiro, o que comprou e quantas vezes a loja repôs itens. São pedidos razoáveis, mas a busca de lojas ainda não aceita esses dados da rota.

Assim, a consulta atual de cartas incolores pressupõe **gerar em sequência os estoques iniciais das lojas normais, sem consumo adicional de Shops entre elas**. Nessas condições, há uma relação estável entre as cartas incolores e a ordem das visitas. Se algum dos processos acima ocorrer durante a partida, será preciso reavaliar os resultados seguintes. As relíquias exclusivas de loja costumam ser ainda mais estáveis. Foi por isso que separei esse filtro das sequências gerais de relíquias e o coloquei na página de lojas. Veja onde encontrá-lo e como contar as visitas em [[shop]].
