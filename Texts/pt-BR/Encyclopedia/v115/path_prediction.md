# Previsão por desenho de rota, recompensas e escolhas pelo caminho

A previsão por desenho de rota parte do estado atual da partida solo. Ela usa a rota que você desenhou e as ações escolhidas para calcular o que poderá ganhar pelo caminho neste ato.

Criei esse recurso para facilitar o planejamento de uma partida com certa semente. Mas, se precisasse preencher cada passo em detalhes, no tempo que levaria para terminar eu já poderia ter jogado e voltado atrás. Por isso, você pode começar vendo o que já dá para determinar e preencher só as escolhas que afetam o resultado quando quiser comparar alternativas.

## Experimente uma rota numa partida solo

Abra o mapa do ato atual e use o pincel do jogo para desenhar do ponto atual para cima. Passe o cursor sobre o início para escolher uma dádiva. Nos eventos, você pode mudar de opção. De início, o cálculo pressupõe que você vence os combates normalmente. Se faltar uma escolha obrigatória, use a parte inferior para voltar até ela. Enquanto isso, veja o que já foi possível calcular antes.

Clique num andar em “Cartas raras” para ir até lá e ver de qual recompensa se trata. A contagem é de andares com resultados. O mesmo andar pode ter várias cartas. Use sua própria [[collections|coleção de cartas]] para procurar as que precisa. Clique em “Fixar cartas”, apague um trecho e siga pelo outro lado. A comparação preserva as recompensas e prateleiras que você viu na hora. Se a parte final da rota ainda não foi calculada, espere antes de concluir que faltam cartas.

## E se eu tiver as Botas Aladas?

Primeiro, escolha um início em que você as consiga. Depois, desenhe até um ponto da fileira acima que não tinha ligação com o atual. Seguir as conexões originais não gasta usos. Ao pular de um caminho para outro, confira ao lado quantos restam. Se mudar o início, os pontos que ficarem fora de alcance vão manter um círculo tracejado. Depois que você sair de fato, consulte a previsão com os usos que ainda restarem no inventário.

## Desenhar rotas na busca e na análise

Na [[analysis|análise de sementes]], segure o botão direito para traçar uma rota, solte para ver a prévia e depois confirme a rota. Durante a partida, use o planejamento da análise para retomar o trecho que ainda dá para percorrer no mesmo mapa. Mesmo depois de adotá-lo, você precisa andar por conta própria. Se sair da rota, pode retomá-la quando os caminhos se encontrarem de novo.

O [[map-routes|desenho avançado da busca]] especifica por quais salas uma rota precisa passar. Ele verifica as conexões originais do mapa sem pressupor que você tenha as Botas Aladas.
