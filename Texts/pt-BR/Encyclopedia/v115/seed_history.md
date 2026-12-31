# O que estamos procurando quando buscamos sementes?

Quando falamos em “uma semente”, o que vemos costuma ser uma sequência de caracteres como esta.

> [[seed:001W48N6QUWB]]

Ao olhar para um código desses, é fácil ter uma impressão.

É mais ou menos assim.

> Códigos diferentes dão partidas diferentes.
> Basta experimentar mais códigos para encontrar mais resultados.

Mas, quando você começa de fato a criar um buscador de sementes, descobre que as coisas são um pouquinho mais estranhas.

## Qual é o tamanho de uma semente?

O STS2 gera sementes de **12 caracteres** por padrão. As sementes naturais do RT2 seguem as mesmas regras.

Para cada posição, há **34 caracteres distintos** no formato normalizado. Ao copiar uma semente, é fácil confundir pares como

> `O` e `0`, `I` e `1`.

Por isso, o jogo converte o texto para maiúsculas, troca `O` por `0` e `I` por `1` e remove os espaços em branco das pontas.

Mas **o jogo aceita outros formatos além daquele que gera por padrão**. O campo de semente personalizada aceita códigos de vários tamanhos. Você pode digitar mais ou menos que esses 12 caracteres.

Contando apenas esses 12 caracteres, temos

> **34¹² ≈ 2,386 × 10¹⁸**

ou aproximadamente

> **2,38 quintilhões de códigos diferentes.**

Já é muita coisa. Esse é o número de combinações que o formato permite. Ao gerar sementes automaticamente, o jogo ainda filtra palavras impróprias.

Agora, o jogo não usa esses 12 caracteres diretamente para produzir cada resultado aleatório.

Há mais uma etapa.

## Por trás da semente existe um hash

O jogo aplica uma função de hash ao texto normalizado da semente para obter um valor interno.

Nas sementes normais, ele usa xxHash64 para obter um valor raiz interno de **64 bits**.

Isso quer dizer que o espaço dos valores raiz internos tem

> **2⁶⁴ ≈ 1,845 × 10¹⁹**

valores possíveis.

E aqui aparece uma relação muito interessante.

> **O espaço de valores raiz de 64 bits é maior até que o espaço dos códigos de semente padrão de 12 caracteres.**

O número `34¹²` equivale a apenas **12,94%** de `2⁶⁴`. Mesmo que cada código padrão correspondesse a um valor raiz diferente, essa seria a cobertura máxima. Se houver colisões de hash, a cobertura real será ainda menor.

Portanto, há valores raiz de 64 bits para os quais não existe uma semente padrão de 12 caracteres correspondente.

Em outras palavras,

> **dentro do jogo há um universo de pontos de partida aleatórios maior que o espaço dos códigos de semente padrão. Com esse formato, só conseguimos chegar a uma parte dele.**

Isso não significa que todos os textos aceitos pelo campo personalizado do jogo também fiquem limitados a esses 12,94%. Mas, só pelo tamanho dos dois espaços, sabemos que muitos valores raiz ficam sem um código padrão de 12 caracteres correspondente.

O RT2 pode calcular o valor raiz a partir do texto da semente ou encontrar primeiro um valor raiz que atenda às condições e depois buscar um texto aceito pelo jogo.

Digamos que eu queira obter Avivar com a Folha da Renovação de Neow. Posso testar cada semente ou começar pelas partidas em que a primeira transformação dá Avivar e depois conferir se Neow oferece Folha da Renovação e se as outras condições são atendidas.

Para sementes naturais, ainda é preciso achar uma sequência de 12 caracteres que o jogo possa gerar aleatoriamente. No modo Pro, o [[searching|intervalo estendido]] permite textos mais longos, dando acesso a partidas antes inacessíveis.

Códigos diferentes ainda podem dar o mesmo hash. Com a mesma versão, a mesma configuração e as mesmas ações relevantes, eles podem partir do mesmo ponto aleatório e dar os mesmos resultados naquilo que interessa. Para saber mais sobre a relação entre o estado aleatório e suas ações, leia [[why-predictable]].

## O que o buscador faz, afinal?

Gosto muito de imaginar todo o espaço de códigos de semente como um céu estrelado.

Cada semente que dá para digitar é uma estrela. Algumas têm nomes diferentes, mas podem levar ao mesmo ponto de partida.

Na grande maioria das vezes, a pergunta que queremos fazer nem é

> “O que existe nesse planeta inteiro?”

Nosso pedido é bem mais simples.

> “Me ajude a achar nesse céu as estrelas com determinada característica.”

Esse é o trabalho do **buscador**.

Por exemplo,

> Quero começar com certa relíquia de Neow.
> Os {{relic:NEOWS_BONES}} precisam oferecer duas relíquias específicas.
> A transformação do {{relic:LEAFY_POULTICE}} precisa dar a carta que eu pedi.
> O chefe do Ato 1 tem que ser um em particular.

O buscador pega uma semente atrás da outra, recupera só a parte do estado aleatório que a condição realmente exige e pergunta

> **Atende ao pedido?**

Se já dá para ter certeza de que não atende, ele passa logo para a próxima. Se ainda não dá para decidir, deixa a candidata para uma verificação posterior.

É também por isso que alguns pedidos que parecem complicadíssimos acabam sendo muito rápidos de filtrar.

Pense nesta sequência.

> Neow → {{relic:NEOWS_BONES}} → {{relic:LEAFY_POULTICE}} → uma transformação específica

Para quem joga, já é uma bela lista de condições.

Mas tudo acontece bem no comecinho e o histórico aleatório que precisamos recuperar é curtíssimo. Veja as opções e as premissas das transformações em [[neow-offer]] e [[neow-transform]].

Do ponto de vista do computador, mal começamos a “pousar” nessa estrela e já sabemos se é a que procuramos.

## A previsão faz outra coisa

A previsão começa com

> **uma semente já definida.**

A pergunta deixa de ser

> “Essa semente atende ao pedido?”

Agora queremos saber

> “O que tem dentro dessa semente?”

Se a busca é procurar estrelas no céu, fazer uma previsão é mais parecido com

> **pousar de verdade numa dessas estrelas e começar a explorá-la.**

Assim que chegamos, já dá para ver muita coisa com facilidade.

Por exemplo,

> O que Neow oferece?
> Quem é o chefe?
> Em que ordem estão as relíquias nas reservas iniciais?
> Como é o mapa?

Essas informações já estão praticamente definidas no início da partida. Para prevê-las, basta explorar um pouquinho.

Mas e se continuarmos perguntando

> **Quais cartas raras vou receber como recompensa depois de vencer o chefe do Ato 1?**

Aí a história muda por completo.

Para descobrir essa recompensa, não adianta saber só

> Semente + Chefe

Ainda faltam informações.

Antes de chegar ao chefe, você pode ter recebido muitas recompensas de combate. Elas vão adiantando o estado aleatório da sequência Rewards. Na recompensa normal de cartas raras do chefe, a chance de carta rara é fixa. O ajuste de raridade acumulado nas recompensas normais não se aplica diretamente aqui. Mas quais cartas raras vão sair ainda depende dos números aleatórios usados antes.

Que rota você seguiu? Quantas lutas enfrentou? Ativou alguma recompensa extra no caminho? Pegou uma relíquia que altera as recompensas?

Tudo isso pode influenciar as cartas que aparecem depois do chefe. Veja as premissas das recompensas em [[combat]].

Então, para responder a essa pergunta, a previsão não pode simplesmente “pular até o fim do Ato 1 para dar uma olhada”.

Ela precisa saber

> **como você chegou até ali.**

### Quanto mais fundo vamos, mais caro fica recuperar o histórico

A dificuldade de prever um resultado depende de muito mais que

> a distância entre esse resultado e o início da partida.

O que pesa mais é

> **quanto do estado anterior precisamos determinar para chegar ao resultado.**

Um resultado que só aparece muito tarde, mas usa um gerador de números aleatórios independente, pode ser muito fácil de prever.

Por outro lado, uma recompensa que vem já no Ato 1 pode ser difícil de prever diretamente se depender do estado acumulado ao longo do caminho.

Hoje você pode consultar primeiro o que já sabemos na [[analysis|análise de sementes]]. Depois de começar uma partida solo, pode partir da situação atual e simular os ganhos do ato de acordo com a [[path-prediction|rota que desenhou]] e suas escolhas. As decisões que ainda não tomou continuam nas suas mãos.

## E o buscador consegue achar todas as sementes?

Quero ajudar você a encontrar o mais rápido possível uma semente que realmente queira jogar. Cada busca começa com um intervalo. Primeiro, usamos as condições mais baratas de calcular para eliminar as candidatas que claramente não servem. Depois, verificamos as que sobraram. Se a semente aparece como “Confirmada”, ela passou pela verificação final do modelo para aquela consulta. Se faltaram informações para concluir a verificação ou você decidiu pulá-la, aparece como “Não confirmada”.

Veja uma escolha que faz diferença na prática. Ao buscar sementes pelo mapa, você pode marcar “Ativar filtro rápido de mapas com perdas”. Ele faz uma primeira seleção com uma versão intermediária do mapa e pode descartar cedo algumas sementes que, no fim, atenderiam ao pedido. Se quiser preservar essas oportunidades, deixe o filtro desligado para a busca usar o mapa completo. Veja [[map-generation|Geração do mapa]].

Se combinar várias condições raríssimas e a busca não encontrar nada, confira primeiro o tamanho do intervalo percorrido e quais são os requisitos do alvo. Provar que não existe uma única estrela assim no céu inteiro já é outro trabalho. Veja [[reading-guide]] e [[faq]].

## Por que parei de adaptar o RT2 à versão 0.107?

Há motivos de engenharia e motivos ligados ao próprio espaço de sementes.

Nas versões 0.107.1 e 0.108.0, que conferi, a semente resulta em um **valor raiz de 32 bits**.

O limite teórico é de apenas

> **2³² ≈ 4,29 bilhões.**

A partir da versão 0.109.0, as sementes normais usam hash de 64 bits.

Passamos de

> 4,29 bilhões

para um espaço de valores raiz internos muito maior.

Para jogar normalmente, 4,29 bilhões já é muita coisa.

Mas, para um buscador como o RT2, em que vamos combinando cada vez mais condições, esse espaço logo começa a parecer apertado.

Imagine uma condição que, em média,

> aconteça uma vez a cada dez milhões de pontos de partida diferentes.

Acrescente mais algumas exigências raras e podem sobrar pouquíssimas oportunidades. As condições nem sempre são independentes, então não dá para simplesmente multiplicar as probabilidades. Mas, no espaço antigo, com no máximo cerca de 4,29 bilhões de valores raiz, é bem fácil imaginar que

> **não exista um único resultado em todo o espaço.**

Nem usar códigos de semente mais longos permite ultrapassar esse limite. As versões novas nos dão mais oportunidades de exploração, mas também não garantem que toda combinação tenha solução.

Ao mesmo tempo, hoje o RT2 já precisa manter

> buscas com GPU,
> previsões mais complexas de Neow e relíquias,
> multijogador,
> mapas,
> compatibilidade com ambientes com mods
> e cada vez mais condições que combinam várias mecânicas.

Levar tudo isso de volta à versão 0.107 com compatibilidade completa seria muito difícil. Trocar o algoritmo de hash é só uma parte do trabalho.

Precisaríamos conferir de novo as interfaces, os conjuntos de candidatos, o consumo de números aleatórios e as mecânicas do jogo antigo, fazer as adaptações e mantê-las em dia por muito tempo.

Assumir esse custo de compatibilidade e manutenção para um espaço de sementes bem menor, onde talvez nem exista uma solução quando combinamos condições extremas?

> **Para mim, já não compensa muito.**

Por isso, o RT2 concentra a maior parte dos esforços nas versões seguintes.

Ainda vejo valor nas sementes da versão 0.107.

Só que, para uma ferramenta cujo objetivo é cada vez mais

> **“ajudar os jogadores a encontrar sementes muito extremas e muito específicas”**,

o espaço maior de sementes das versões novas já é, por si só, uma parte muito importante da solução.
