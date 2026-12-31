# Por que a fila de eventos e os encontros reais podem diferir?

Prever a fila de eventos de cada ato de uma semente custa relativamente pouco e dá uma informação muito útil. Já para responder “Posso encontrar determinado evento na primeira interrogação?”, as contas e as decisões mudam. Primeiro, a interrogação precisa virar uma sala de evento. Depois, o jogo pula os eventos da fila cujos requisitos você ainda não cumpre ou que já visitou. Assim, o item de posição N da fila pode ser diferente do evento da interrogação de número N.

A rota também pesa. Há caminhos sem nenhuma interrogação e outros com bem poucas. Ter um evento na fila não garante que você vá encontrá-lo em qualquer caminho. Para eventos que dependem do que você fez antes, ainda é preciso saber quanto ouro e vida terá ao chegar, como estará seu baralho, quais outros requisitos vai cumprir e que eventos já visitou. Incluir tudo isso numa busca rápida de sementes tem um custo adicional.

Por isso, para identificar eventos específicos, optei por mostrar no buscador as informações da fila. Ele reconstitui a ordem dos candidatos com a configuração atual, leva em conta a posição dos eventos para o início escolhido e exclui os que já dá para saber que são inválidos por regras fixas. Cabe a você avaliar os requisitos que dependem do futuro. Acho que essas informações já ajudam bastante a encontrar oportunidades. Para saber se o encontro vai acontecer, ainda é preciso olhar o mapa e o andamento da partida. Cada ato tem sua própria fila, mesmo quando há candidatos compartilhados entre atos.

## Filtre primeiro o tipo de sala das interrogações

Às vezes, você só quer evitar que as primeiras interrogações virem combates ou baús, sem precisar garantir um evento específico. Na página de eventos, dá para exigir **salas de evento na primeira interrogação, nas 2 primeiras ou nas 3 primeiras do Ato 1**.

O cálculo segue a ordem em que você entra nas interrogações e ignora as restrições de tipo de sala causadas por lojas adjacentes. Só conta como posse de {{relic:JUZU_BRACELET}} se você especificar que vai pegar a relíquia no início. No multijogador, basta que um dos jogadores indique isso. O filtro não simula ganhar ou perder a relíquia pelo caminho.

Quando muda o ato, as probabilidades dos tipos de sala voltam aos valores iniciais, mas a sequência aleatória das interrogações continua de onde parou no ato anterior. As salas dos Atos 2 e 3 dependem de quantas interrogações você visitou antes. Por isso, incluí esse filtro só para o Ato 1. Depois de obter a semente, escolha as rotas dos atos anteriores no [[map|mapa]] para ver o que acontece.

A resposta desse filtro é “Em que tipo de sala as interrogações se transformam primeiro?”. Para saber se o mapa tem interrogações suficientes e se você vai encontrar o evento que deseja, considere também a rota e os requisitos do evento.

Veja os filtros em [[events|Eventos]] e como usar o mapa das informações da semente em [[map|Mapa]].
