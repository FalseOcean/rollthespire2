# Por que dá para prever o futuro?

Se você não comprou nada do mercador falso, por que as mercadorias da próxima loja ainda podem mudar? O mercador falso escolhe os produtos com a sequência aleatória do próprio evento, mas usa `Shops` para definir os preços. Quando você vê esses preços, a sequência que a próxima loja normal vai usar já avançou.

A semente define o ponto de partida de muitos processos aleatórios no Pináculo. Para calcular o resultado de um deles, precisamos saber de qual sequência ele tira os números, quanto essa sequência já avançou e entre quais candidatos ele escolhe. Buscar sementes é trocar de semente uma por uma e calcular o trecho que interessa a você para ver se dá o resultado desejado. Para entender como o código da partida vira um ponto de partida, leia [[seed-history|O que estamos procurando quando buscamos sementes?]].

Gerar cartas e sortear a raridade das relíquias não exclusivas de uma loja normal faz a sequência das lojas avançar. Gerar recompensas de combate usa `Rewards`. Quando você vê a recompensa, os números aleatórios já foram usados. Mesmo que pule a recompensa, as próximas vão continuar do ponto a que essa sequência chegou.

Se você transformou uma carta com a Folha da Renovação e depois abriu a Caixa de Pandora, a caixa continua usando sua sequência pessoal `Transformations`. Transformar cartas no Bosque Mórfico usa a sequência do evento. Mesmo que duas aberturas da Caixa de Pandora partam da mesma posição aleatória, o número de Golpes e Defesas básicos removíveis que sobraram no baralho determina quantas cartas a caixa pode transformar.

## Quantos números aleatórios um embaralhamento usa?

Efeitos como o da Tintura de Guerra, que embaralham as candidatas, tiram um número da sequência original e com ele iniciam uma sequência temporária que cuida de todo o embaralhamento. Uma candidata a mais pode mudar o resultado, mas a sequência original ainda avança só um passo. Para sortear a maldição final, os Dados de Neow continuam tirando números da mesma sequência pessoal usada pela Tintura de Guerra. Veja como preencher as condições da cápsula ao filtrar maldições em [[neow-bones-curse|A maldição final dos Dados de Neow]].

Para prever mais adiante, às vezes precisamos saber também que caminho você vai seguir, quantos combates vai enfrentar e o que vai escolher nos eventos. Mesmo quando conseguimos simular um resultado com essas escolhas, ainda precisamos ver se a busca permite expressar diretamente a condição que você quer. Veja exemplos em [[events|Eventos]] e [[event-transform-results|Transformações em eventos]].
