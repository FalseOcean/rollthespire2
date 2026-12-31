# 보스와 막별 지역

> 규칙 기준은 Slay the Spire 2 Beta 0.115.0입니다.

RT2에서는 1막의 지역과 각 막의 보스, A10 마지막 막의 더블 보스 조합을 순서까지 지정해 검색할 수 있습니다. 모두 시작할 때 생성되므로 보스 방에 도착하기 전에도 알 수 있습니다.

## 막별 지역과 발견 기록

| 막 | 지역 |
| --- | --- |
| 1막 | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| 2막 | {{act:HIVE}} |
| 3막 | {{act:GLORY}} |

0.115.0에서 지역이 무작위로 바뀌는 건 1막뿐입니다. 지역마다 적, 이벤트, 보스 등 세계를 구성하는 내용이 다릅니다.

게임은 먼저 해금된 1막 후보를 가져옵니다. 모두 해금했고 두 곳 다 발견한 상태라면 {{act:OVERGROWTH}}과 {{act:UNDERDOCKS}}의 확률은 각각 1/2입니다.

싱글플레이에서는 기본 지역 외에 해금은 했지만 아직 발견하지 못한 지역이 있다면 그쪽이 우선입니다. 그래서 {{act:UNDERDOCKS}}를 막 해금했다면 게임이 바로 그곳을 고를 수도 있습니다. 발견 기록이 남은 뒤에는 다시 정상적으로 무작위 선택합니다. 시작 설정에서 1막을 지정했다면 지정한 결과를 사용합니다.

## 지역별 보스 후보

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

보통은 막마다 해당 지역의 보스 셋 중 하나를 각각 1/3의 확률로 뽑습니다. {{encounter:WATERFALL_GIANT_BOSS}}은 {{act:UNDERDOCKS}} 소속이므로 {{act:OVERGROWTH}}과 조합할 수 없습니다.

보스를 뽑을 때는 이벤트, 일반 전투, 엘리트 등과 함께 계속 진행되는 세계 난수 상태를 사용합니다. 지역이 달라지면 후보와 앞선 세계 생성 단계도 달라집니다. RT2는 실제 지역부터 정하고 해당 지역의 세계 생성 과정을 재현해 어떤 보스가 나오는지 알아냅니다.

## A10의 더블 보스

A10 마지막 막에서는 첫 보스를 평소처럼 고른 뒤 남은 둘 중에서 두 번째 보스를 고릅니다. 같은 보스가 두 번 나오지는 않습니다.

예를 들어 {{act:GLORY}}에서 {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}}를 지정하면 기본 확률은 **1/3 × 1/2 = 1/6**입니다. 순서에도 의미가 있습니다. RT2에서는 첫 번째와 두 번째 보스를 따로 지정할 수도 있고 보스 조건과 막의 지역을 함께 검색할 수도 있습니다.

## 강한 적은 몇 번째 전투에서 처음 나올까요?

시드 분석에서는 일반 전투와 엘리트의 순서를 따로 볼 수 있습니다. 일반 전투는 처음 몇 번 약한 적이 나옵니다. {{act:UNDERDOCKS}}에서는 일반 전투 네 번째 칸이 첫 강적이지만 {{act:HIVE}}에서는 세 번째 칸입니다. 물음표에서 일반 전투가 나와도 한 칸 진행합니다. 계속 적을 피해 간다면 뒤에 있는 몇 조는 그 막이 끝날 때까지 못 볼 수도 있습니다.
