# Chefes e variantes dos atos

> Mecânicas da versão Beta 0.115.0 de Slay the Spire 2

No RT2 você pode filtrar a variante do Ato 1, os chefes de cada ato e a dupla de chefes do último ato na A10, inclusive a ordem em que aparecem. O jogo gera tudo isso no começo da partida. Você pode descobrir quem vai enfrentar bem antes de chegar à sala do chefe.

## Variantes e registro de descobertas

| Posição | Variante |
| --- | --- |
| Ato 1 | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| Ato 2 | {{act:HIVE}} |
| Ato 3 | {{act:GLORY}} |

Na versão 0.115.0, só o Ato 1 tem uma variante aleatória. Cada variante tem seus próprios inimigos, eventos, chefes e outros elementos do mundo.

Primeiro, o jogo reúne as variantes desbloqueadas do Ato 1. Com tudo desbloqueado e as duas já descobertas, {{act:OVERGROWTH}} e {{act:UNDERDOCKS}} têm 1/2 de chance cada.

Em partidas solo, uma variante que já foi desbloqueada, mas ainda não foi descoberta, tem prioridade sobre a padrão. Por isso, logo depois de desbloquear {{act:UNDERDOCKS}}, você pode ir direto para lá. Depois que a descoberta fica registrada, volta o sorteio normal. Se você definiu o Ato 1 nas configurações da partida, vale a variante escolhida.

## Chefes de cada variante

### {{act:OVERGROWTH}}

- {{encounter:VANTOM_BOSS}}
- {{encounter:CEREMONIAL_BEAST_BOSS}}
- {{encounter:THE_KIN_BOSS}}

### {{act:UNDERDOCKS}}

- {{encounter:WATERFALL_GIANT_BOSS}}
- {{encounter:SOUL_FYSH_BOSS}}
- {{encounter:LAGAVULIN_MATRIARCH_BOSS}}

### {{act:HIVE}}

- {{encounter:THE_INSATIABLE_BOSS}}
- {{encounter:KNOWLEDGE_DEMON_BOSS}}
- {{encounter:KAISER_CRAB_BOSS}}

### {{act:GLORY}}

- {{encounter:QUEEN_BOSS}}
- {{encounter:TEST_SUBJECT_BOSS}}
- {{encounter:AEONGLASS_BOSS}}

Em condições normais, cada ato sorteia um dos três chefes da sua variante, com 1/3 de chance para cada um. O chefe {{encounter:WATERFALL_GIANT_BOSS}} pertence a {{act:UNDERDOCKS}} e não pode aparecer em {{act:OVERGROWTH}}.

O sorteio dos chefes usa a mesma sequência aleatória do mundo que gera eventos, encontros normais, elites e outros elementos. Essa sequência avança a cada uso. Quando muda a variante, mudam tanto os candidatos quanto as etapas anteriores da geração do mundo. O RT2 primeiro determina a variante da partida e depois reproduz a geração do mundo dessa variante para identificar o chefe.

## A dupla de chefes na A10

No último ato da A10, o jogo escolhe o primeiro chefe como de costume. Depois escolhe o segundo entre os dois restantes. O mesmo chefe nunca se repete.

Por exemplo, em {{act:GLORY}}, a chance básica de sair {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} é de **1/3 × 1/2 = 1/6**. A ordem importa. O RT2 permite especificar o primeiro e o segundo chefe separadamente e combinar os filtros de chefes com a variante do ato.

## Em que combate aparece o primeiro grupo forte?

A análise de sementes mostra em separado a ordem dos combates normais e a das elites. Os primeiros combates normais são contra grupos fracos. Em {{act:UNDERDOCKS}}, o primeiro grupo forte ocupa a quarta posição dos combates normais. Em {{act:HIVE}}, já vem na terceira. Uma interrogação que vira combate normal também avança uma posição. Se você passar o ato desviando dos inimigos, talvez nem veja os últimos grupos da fila.
