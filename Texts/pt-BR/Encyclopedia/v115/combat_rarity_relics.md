# Cartas raras e relíquias que mudam as recompensas de combate

Por que é tão difícil ver uma carta rara nos primeiros combates normais? E por que pegar o Cilindro de Oração muda também as recompensas seguintes? Cada vez que o jogo gera uma carta de recompensa normal, a raridade dela entra no cálculo da chance da próxima.

## Ajuste de raridade

| Parâmetro | A0 a A6 | A7+ |
| --- | --- | --- |
| Chance básica de rara em combate normal | 3% | 1,49% |
| Aumento por carta que não seja rara | +1 ponto percentual | +0,5 ponto percentual |
| Ajuste inicial e após sair uma rara | -5% | -5% |
| Limite do ajuste | +40% | +40% |

Para cada carta de recompensa normal, o jogo sorteia primeiro a raridade e depois a carta. A chance de sair uma rara é a taxa básica mais o ajuste atual. Na A0, logo depois de reiniciar o ajuste, 3% mais -5% ainda dá menos de zero. Nenhuma das três cartas da recompensa normal pode ser rara. A cada carta que não for rara, o ajuste sobe 1 ponto percentual. Depois das três, a próxima já tem 1% de chance de ser rara. Se a primeira carta de um grupo sair rara, o cálculo das outras duas já usa o ajuste reiniciado. Isso vale mesmo que você pule o grupo inteiro sem pegar carta nenhuma.

Os chefes seguem regras próprias. Quando um chefe dá uma recompensa de cartas de combate, oferece diretamente cartas raras e também reinicia o ajuste em -5%.

## {{relic-icon:PRAYER_WHEEL}} e os Caramelos Duradouros

Depois de um combate normal contra monstros, {{relic:PRAYER_WHEEL}} acrescenta uma recompensa inteira de três cartas. Esse grupo extra segue as regras dos combates normais, continua usando Rewards e também consulta e atualiza o ajuste de raridade.

Quando o efeito de {{relic-icon:LASTING_CANDY}} é ativado, a recompensa ganha uma carta de Poder e passa de três para quatro cartas. Em combates normais, essa carta usa diretamente a chance básica de rara, de 3% na A0 a A6 e de 1,49% na A7+. Por isso, mesmo quando as três cartas normais ainda não podem ser raras, a de Poder dos caramelos pode. Ela consome Rewards, mas, seja qual for a raridade sorteada, o ajuste normal fica intacto.

Já {{relic:WING_CHARM}} escolhe uma das cartas de recompensa que aceitam o encantamento Célere e a encanta. Sempre que houver uma carta adequada, essa escolha usa sua própria sequência Rewards. As próximas recompensas continuam a partir da nova posição.

## {{relic-icon:WHITE_BEAST_STATUE}} e a chance de receber poções

Em combates normais, a chance de receber uma poção começa em 40%. Se não sair nenhuma no primeiro, a chance sobe para 50% no próximo. Se sair, cai para 30%. Daí em diante, a cada tentativa, a chance sobe se não sair uma poção e cai se sair, sempre em 10 pontos percentuais.

A relíquia {{relic:WHITE_BEAST_STATUE}} dá uma recompensa de poção diretamente, pulando o sorteio que decide se ela aparece. A chance acumulada fica como estava. O jogo ainda precisa sortear a raridade e qual poção vai sair.

## Quais efeitos entram na busca do RT2?

Primeiro, veja o que você realmente pegou no início com Neow. Por exemplo, {{relic-icon:SMALL_CAPSULE}} pode ter dado {{relic:PRAYER_WHEEL}}, você pode ter usado {{relic-icon:NEOWS_BONES}} para conseguir {{relic-icon:LARGE_CAPSULE}} e recebido {{relic:LASTING_CANDY}}, ou uma cápsula pode ter dado {{relic:WHITE_BEAST_STATUE}}.

A busca incorpora à sequência de recompensas os efeitos já modelados das relíquias que você de fato tem ao começar. Por exemplo, numa busca solo, mesmo que você não tenha especificado o conteúdo da cápsula, se ela der o Cilindro de Oração, o grupo extra de cartas entra na conta. Se não der para determinar como o início afeta as recompensas, os resultados envolvidos ficam sem confirmação. Veja em [[neow-capsule]] os efeitos ativados assim que você pega uma relíquia.

Se você só exigiu que o Cilindro de Oração esteja na fila de relíquias futuras, isso diz respeito à oportunidade de pegá-lo mais tarde. As recompensas dos primeiros combates continuam dependendo das relíquias que você de fato tinha ao começar.

## Quando {{card:THE_HUNT}} funciona em combate

Quando você dá o golpe fatal com {{card:THE_HUNT}} e ativa seu efeito, também ganha um grupo extra de três cartas. As regras de geração desse grupo são bem definidas. Já a ativação depende de você comprar a carta, jogá-la e dar o golpe fatal na partida. O filtro de recompensas de combate do RT2 pressupõe que essa recompensa extra ainda não ocorreu.
