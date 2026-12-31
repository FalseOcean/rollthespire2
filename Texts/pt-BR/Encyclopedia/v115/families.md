# Como as famílias reúnem cálculos relacionados

Meu objetivo a longo prazo é que todo pedido de busca de sementes que um jogador consiga descrever um dia tenha uma solução rápida, correta e fácil de usar. Para isso, procuro traduzir esses pedidos em condições claras e compilá-las em cálculos que o buscador consiga executar em alta velocidade. É um compromisso de acompanhar as mecânicas do jogo e as necessidades dos jogadores ao longo do tempo, manter o que existe, preencher lacunas e continuar otimizando. As famílias são uma forma de organizar os cálculos e avançar aos poucos nessa direção.

## Uma semente, muitas perguntas

Talvez você queira começar com uma relíquia, encontrar determinada carta nos primeiros combates, conseguir o resultado desejado num evento e ainda ter um mapa que combine com seu estilo de jogo. Juntas, essas exigências formam um pedido de busca.

A partir da semente, o buscador reconstitui os processos aleatórios de que precisa para responder a essas perguntas. Às vezes basta um sorteio. Outras vezes é preciso gerar várias recompensas em sequência, embaralhar ou percorrer uma lista de candidatos. No caso do mapa, ainda é preciso gerar e organizar as rotas. Cada cálculo tem seu procedimento e seu custo.

Algumas dessas tarefas estão intimamente ligadas. Podemos preparar os requisitos de uma só vez, continuar a sequência aleatória de onde ela parou e até verificar vários alvos com o mesmo cálculo. Agrupo essas observações e cálculos relacionados em uma família para processá-los em conjunto.

Ao dividir as famílias, levo em conta as premissas em comum, o consumo de números aleatórios, o custo dos cálculos e o que cada coisa significa no jogo. Por isso, as seções da interface nem sempre correspondem diretamente às famílias. Por exemplo, a oferta de Neow, o conteúdo das cápsulas e a soma de transformações de várias fontes podem ficar a cargo de famílias diferentes. Já as relíquias de loja e as consultas a outras reservas de relíquias podem ficar juntas na família de relíquias.

## Onde concentrar as otimizações

As famílias também dão uma estrutura simples e clara à otimização. Podemos estudar o trabalho necessário para uma família e então organizar e implementar as melhorias dentro dela.

O que dá para preparar de antemão? Quais cálculos aleatórios estamos repetindo sem necessidade? Quais candidatos já dá para eliminar mais cedo? Qual é a melhor forma de executar esse trecho na CPU ou na GPU? Agora temos onde investigar cada questão.

Fica mais fácil enxergar quais contas a família deixou de fazer e quanto tempo economizou. Combinações diferentes de filtros que usam o mesmo cálculo também aproveitam a melhoria. Quando uma família passa a valer mais a pena, a ordem de execução pode refletir essa vantagem já nas próximas buscas.

Assim, temos unidades bem definidas para continuar otimizando ao longo do tempo. Por mais complicada que seja a condição, podemos voltar à família correspondente, analisar o que o cálculo realmente exige e identificar o que ainda vale a pena melhorar.

## Compartilhar de antemão os requisitos conhecidos e manter os cálculos por semente o mais independentes possível

É claro que os resultados das famílias se relacionam. Começar com o Cilindro de Oração muda as recompensas de combate seguintes. A relíquia que sai de uma cápsula também pode influenciar outros cálculos.

Se você já exigiu que o personagem pegue o Cilindro de Oração no início, sabemos disso antes de começar a busca. A família de recompensas de combate pode preparar o cálculo pressupondo que você tem o Cilindro. A família de Neow verifica se a semente de fato permite o início pedido. Cada uma ainda precisa avançar corretamente as sequências aleatórias que usa.

Assim, ao preparar os dados, podemos levar em conta o pedido inteiro e manter os cálculos de cada semente o mais independentes possível. Cada família parte da mesma semente e das premissas já preparadas para recuperar o estado de que precisa. Em geral, o que uma família passa para a outra é a identificação das sementes que sobraram.

Isso também dá flexibilidade à ordem de execução. A família de recompensas de combate já sabe que você tem que pegar o Cilindro de Oração. Ela pode começar sem esperar que a família de Neow processe cada semente só para passar essa informação. No fim, a mesma semente e um conjunto de escolhas compatíveis ainda precisam atender ao pedido inteiro.

## Até onde é preciso calcular o conteúdo da cápsula?

Você também pode pedir apenas uma cápsula no início, sem ter em mente nenhuma relíquia específica dentro dela. Para filtrar as recompensas de combate seguintes, é preciso descobrir o que a cápsula daquela semente realmente deu. Em buscas solo, mesmo que você não tenha incluído o Cilindro de Oração nas condições, se pegar a relíquia, o número de grupos de recompensa muda. As próximas perguntas determinam quais fatos precisamos levar adiante. Veja [[combat-rarity-relics|Cartas raras e relíquias que afetam as recompensas]].

É por isso que às vezes uma família reproduz uma ação anterior. Uma escolha bem definida pode ligar vários trechos do cálculo. Às vezes basta saber quantos passos a sequência aleatória avançou. Em outros casos, é preciso gerar o conjunto inteiro de opções para descobrir qual resultado usar a seguir. Podemos usar as condições que você já especificou para preparar esses cálculos.

## A ordem das verificações depende do custo e de quantas sementes cada uma elimina

Com as famílias, podemos filtrar uma semente por etapas. As candidatas que já sabemos que não servem saem cedo. As famílias seguintes só processam o que sobrou.

Mesmo um filtro muito seletivo pode não compensar logo de saída. Imagine que A gaste 1 unidade de processamento por semente e elimine nove em cada dez. B gasta 10 unidades e elimina noventa e nove em cada cem. No caso simples de filtros independentes com custo por semente quase constante, sai mais barato deixar A eliminar a maioria das candidatas e passar para B só a pequena fração restante.

Podemos expressar essa relação assim.

```text
c = custo de processar uma entrada de uma etapa
s = proporção que permanece
1-s = proporção eliminada

Custo por eliminação = c / (1-s)
```

Quanto menor o valor, menos trabalho esperamos gastar para eliminar uma candidata e mais compensa dar prioridade à etapa. O planejador (Planner) pode usar esses dados para definir a ordem aos poucos. A maior parte do tratamento de condições complexas e das otimizações específicas fica dentro das famílias.

Na execução, ainda entram em jogo as condições já atendidas, a diferença entre receber a entrada completa e receber candidatas esparsas e os limites das combinações já implementadas. O objetivo desse modelo simples é obter uma ordem razoável e útil. Ele não garante a melhor ordem possível para toda combinação de condições relacionadas e todo equipamento.

## Estimativas e verificações a serviço da busca

Estimar os custos das famílias deve, antes de tudo, ajudar a busca. Assim os cálculos que mais compensam ganham uma posição adequada e as novas otimizações podem ser aproveitadas logo. Uma estimativa aproximada com fundamento já serve. Mesmo se faltar uma estimativa, a busca deve poder prosseguir sempre que houver como executá-la.

A probabilidade das condições, a proporção de sementes que passa por uma família e a estimativa de tempo restante (ETA) têm funções diferentes. A raridade do pedido completo pode dizer pouco sobre quantas candidatas uma família consegue eliminar cedo. Já para saber quanto falta esperar, precisamos levar em conta o plano de execução escolhido. A ETA ainda pode melhorar, mas serve primeiro como referência. Refiná-la não deveria exigir que cada combinação de condições e opções tenha seu custo calculado de antemão.

As sementes que passam pelos filtros rápidos das famílias ainda precisam da avaliação final com o pedido completo e as premissas declaradas. Só recebem a marca de confirmadas aquelas para as quais dá para comprovar que tudo foi atendido. As candidatas sem confirmação mantêm esse estado. Se você ativar o [[map-generation|filtro rápido de mapas com perdas]], poderá deixar escapar algumas sementes no meio do caminho. As restantes passam pela verificação normal com o mapa completo.

As famílias nos dão uma unidade de trabalho para continuar desenvolvendo e otimizando os cálculos e ajudam a explicar essas escolhas. Conforme surgirem novas mecânicas e pedidos de jogadores, vou continuar completando e melhorando cada uma delas para que cada vez mais pedidos se tornem filtros realmente úteis.
