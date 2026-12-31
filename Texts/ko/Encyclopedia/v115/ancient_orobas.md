# 오로바스의 분기별 후보와 {{relic:SEA_GLASS}}, 조건이 붙는 선택지

풀의 복잡한 유리를 찾으려면 먼저 {{relic:SEA_GLASS}}가 뽑혀야 하고 대상 캐릭터도 마침 풀이어야 합니다. 오로바스는 자리마다 규칙이 다릅니다. 아래는 일반 모드의 확률입니다. 플레이 환경은 [[default-environment]]를 참고하세요.

## 첫 번째 자리는 특수 후보를 정한 뒤 셋 중 하나를 뽑습니다

{{relic:ELECTRIC_SHRYMP}}와 {{relic:GLASS_EYE}}은 항상 후보에 들어갑니다. 세 번째 후보는 **1/3**의 확률로 {{relic:PRISMATIC_GEM}}, **2/3**의 확률로 {{relic:SEA_GLASS}}가 됩니다. 그다음 세 후보 중 하나를 같은 확률로 뽑습니다.

| 유물 | 최종 제시 확률 |
| --- | --- |
| {{relic:ELECTRIC_SHRYMP}} | 1/3, 약 33.33% |
| {{relic:GLASS_EYE}} | 1/3, 약 33.33% |
| {{relic:SEA_GLASS}} | 2/9, 약 22.22% |
| {{relic:PRISMATIC_GEM}} | 1/9, 약 11.11% |

네 가지 모두 나올 수 있으며 {{relic:SEA_GLASS}}는 {{relic:PRISMATIC_GEM}}보다 두 배 자주 보입니다.

### {{relic:SEA_GLASS}}는 대상 캐릭터도 무작위로 정합니다

게임은 먼저 해금된 다른 캐릭터 중 하나를 뽑습니다. 첫 번째 자리에 {{relic:SEA_GLASS}}가 나오면 그 캐릭터의 카드 목록을 사용합니다. 여섯 캐릭터를 모두 해금했다면 현재 캐릭터를 빼고 대상이 다섯이므로 **바다 유리가 나오면서 원하는 캐릭터를 정확히 가리킬** 확률은 **2/9 × 1/5 = 2/45, 약 4.44%**입니다. 풀을 해금한 채 다른 캐릭터로 플레이한다면 RT2의 바다 유리 검색에서 풀을 지정하세요. 그렇게 찾는 게 바로 복잡한 유리입니다. 일부 캐릭터만 해금했다면 실제로 뽑을 수 있는 캐릭터 수로 계산합니다.

## 두 번째 자리에서는 고정 후보 넷 중 하나를 뽑습니다

{{relic:ALCHEMICAL_COFFER}}, {{relic:DRIFTWOOD}}, {{relic:RADIANT_PEARL}}, {{relic:SAND_CASTLE}}이 각각 **25%**입니다.

## 세 번째 자리에서는 시작 유물과 고유 카드가 남아 있는지 봅니다

{{relic:TOUCH_OF_OROBAS}}이 나오려면 아래 시작 유물 중 하나를 여전히 갖고 있어야 합니다.

| 시작 유물 | 강화된 유물 |
| --- | --- |
| {{relic:BURNING_BLOOD}} | {{relic:BLACK_BLOOD}} |
| {{relic:RING_OF_THE_SNAKE}} | {{relic:RING_OF_THE_DRAKE}} |
| {{relic:DIVINE_RIGHT}} | {{relic:DIVINE_DESTINY}} |
| {{relic:BOUND_PHYLACTERY}} | {{relic:PHYLACTERY_UNBOUND}} |
| {{relic:CRACKED_CORE}} | {{relic:INFUSED_CORE}} |
| {{relic:SONG_BOW}} | {{relic:STORYTELLER}} |

{{relic:ARCHAIC_TOOTH}}은 해당 고유 시작 카드가 덱에 남아 있는지 봅니다.

| 시작 카드 | 교체 결과 |
| --- | --- |
| {{card:BASH}} | {{card:BREAK}} |
| {{card:NEUTRALIZE}} | {{card:SUPPRESS}} |
| {{card:UNLEASH}} | {{card:PROTECTOR}} |
| {{card:FALLING_STAR}} | {{card:METEOR_SHOWER}} |
| {{card:DUALCAST}} | {{card:QUADCAST}} |
| {{card:FOOLISH_SHOT}} | {{card:DIVINE_SHOT}} |

대상이 둘 다 남아 있으면 두 유물의 확률은 각각 **50%**입니다. 하나만 남으면 해당 선택지가 반드시 나오고 둘 다 없으면 세 번째 자리가 잠깁니다. 예를 들어 풀이 노래의 활을 잃었어도 얼빠진 사격이 남아 있다면 고대의 이빨이 나와 이 카드를 신성한 사격으로 바꿀 수 있습니다.

세 번째 자리를 검색할 때는 오로바스를 만날 때의 유물과 덱을 기준으로 입력하세요. 자격에 관한 전제는 [[ancient]], 난수 원리는 [[why-predictable]]을 참고하세요.
