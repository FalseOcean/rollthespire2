# A condição vale para uma rota ou para todas?

“Quero uma rota em que eu possa enfrentar 5 elites” e “Quero passar por no máximo 1 fogueira e 3 elites, qualquer que seja o caminho” são pedidos diferentes. Para o primeiro, basta achar uma rota. Para o segundo, é preciso verificar todas. Contamos as rotas completas, do início ao chefe. As 5 elites podem estar espalhadas pelo caminho.

## Mínimo, máximo e sentido da comparação

A **quantidade garantida (Guaranteed)** é o menor valor entre todas as rotas completas. O **máximo alcançável (Reachable Max)** é o maior. Combine cada um com “pelo menos” ou “no máximo” para definir se a exigência vale para uma rota ou para todas.

| Condição | O que significa na prática |
| --- | --- |
| `Quantidade garantida ≥ K` | Todas as rotas passam por pelo menos K pontos do tipo escolhido |
| `Quantidade garantida ≤ K` | Existe uma rota que passa por no máximo K pontos do tipo escolhido |
| `Máximo alcançável ≥ K` | Existe uma rota que passa por pelo menos K pontos do tipo escolhido |
| `Máximo alcançável ≤ K` | Todas as rotas passam por no máximo K pontos do tipo escolhido |

Para encontrar uma rota com 5 elites, peça um máximo alcançável de pelo menos 5 elites. Para limitar qualquer caminho a 1 fogueira e 3 elites, defina os máximos alcançáveis de fogueiras e elites como no máximo 1 e no máximo 3, respectivamente.

No modo cotidiano, você pode escolher uma meta de quantidade por ato e pedir um mínimo de elites, fogueiras ou interrogações. A opção de somar os três atos reúne os máximos alcançáveis de pontos do mesmo tipo nos três atos da mesma semente. Dá para combiná-la com metas por ato.

## Quando vários tipos de sala precisam estar na mesma rota

Um mapa pode ter uma rota com 5 elites e outra com 4 fogueiras. Mesmo que os dois máximos atendam às metas, ainda falta saber se dá para passar pelos dois tipos de sala no mesmo caminho. Para exigir uma única rota, escolha o ato e abra “Desenho avançado”. A rota dividida em grupos passa a ser a meta daquele ato. Você ainda pode filtrar propriedades do mapa junto com ela.

Por exemplo, quero visitar uma loja, enfrentar duas elites e depois ir a uma fogueira. Tanto faz se a loja vem antes ou depois das elites. Arraste uma loja e dois pontos de elite, selecione os três com um retângulo para formar um grupo e coloque a fogueira sozinha em seguida. Só depois de passar pelas três salas do primeiro grupo é que uma fogueira pode satisfazer o segundo. Pode haver combates normais, interrogações e outras salas no meio do caminho. As duas elites precisam ocupar pontos diferentes. O combate normal fixo do início e a fogueira fixa antes do chefe não contam para os pontos desenhados à mão. Os baús ficam fora da sequência. Ao encontrar uma semente, você pode ver nos resultados uma rota que atende a esse conjunto de condições.

## Combates normais obrigatórios no início

Essa propriedade conta quantos combates normais consecutivos são inevitáveis ao começar. Um valor de 6 significa que, seja qual for a bifurcação escolhida no início, você vai passar primeiro por seis salas de combate normal. A sequência termina assim que surge uma sala de outro tipo na rota.
