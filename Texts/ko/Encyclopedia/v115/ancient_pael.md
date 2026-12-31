# 파엘의 세 후보 목록과 서로 다른 가중치

파엘은 세 자리마다 유물을 하나씩 제시합니다. 첫 번째는 고정된 후보 중에서 뽑고, 두 번째는 덱의 영향을 받으며 가중치도 있습니다. 세 번째는 이벤트 반려동물이 이미 있는지에 따라 달라집니다. 아래 후보와 확률은 기본 게임 0.115.0 기준입니다. 환경은 [[default-environment]]를 참고하세요.

## 첫 번째 자리에서는 고정 후보 셋 중 하나를 뽑습니다

{{relic:PAELS_FLESH}}, {{relic:PAELS_HORN}}, {{relic:PAELS_TEARS}}이 항상 후보에 들어가며 확률은 각각 **1/3**입니다.

## 두 번째 자리의 등장 조건과 가중치

{{relic:PAELS_WING}}와 {{relic:PAELS_GROWTH}}은 항상 후보에 들어갑니다. 나머지 두 개에는 다음 조건이 붙습니다.

- {{relic:PAELS_CLAW}}은 현재 덱에 **‘점착’을 인챈트할 수 있는 수비 카드가 3장 이상** 있어야 합니다. 수비 태그만으로는 부족하고 인챈트 규칙에도 맞아야 합니다.
- {{relic:PAELS_TOOTH}}은 현재 덱에 **정상적으로 제거할 수 있는 카드가 5장 이상** 있어야 합니다.

{{relic:PAELS_WING}}와 조건을 충족한 {{relic:PAELS_CLAW}}, {{relic:PAELS_TOOTH}}의 가중치는 **각각 2**인 반면 {{relic:PAELS_GROWTH}}은 **1**뿐입니다. 그래서 네 유물의 확률이 같지 않습니다.

| 조건이 있는 두 유물의 등장 가능 여부 | {{relic:PAELS_WING}} | {{relic:PAELS_CLAW}} | {{relic:PAELS_TOOTH}} | {{relic:PAELS_GROWTH}} |
| --- | --- | --- | --- | --- |
| 둘 다 불가 | 2/3 | 0 | 0 | 1/3 |
| {{relic:PAELS_CLAW}}만 가능 | 2/5 | 2/5 | 0 | 1/5 |
| {{relic:PAELS_TOOTH}}만 가능 | 2/5 | 0 | 2/5 | 1/5 |
| 둘 다 가능 | 2/7 | 2/7 | 2/7 | 1/7 |

{{relic:PAELS_WING}}만 찾더라도 나머지 두 유물의 조건을 실제와 맞게 입력하세요. 둘이 후보에 들어오면 {{relic:PAELS_WING}}의 확률이 **2/3**에서 **2/7**로 바뀝니다.

## 세 번째 자리는 이벤트 반려동물이 있는지에 달렸습니다

이벤트 반려동물이 없으면 {{relic:PAELS_EYE}}, {{relic:PAELS_BLOOD}}, {{relic:PAELS_LEGION}}의 확률이 각각 **1/3**입니다. 이미 있다면 {{relic:PAELS_LEGION}}가 빠지고 {{relic:PAELS_EYE}}과 {{relic:PAELS_BLOOD}}이 각각 **1/2**이 됩니다.

1막 과성장의 {{event:BYRDONIS_NEST}}에서 {{card:BYRDONIS_EGG}}을 얻을 수 있습니다. **알이 덱에 있기만 해도 이미 이벤트 반려동물로 칩니다. 부화시킬 필요가 없습니다.** 그러니 이 상태로 파엘을 만나면 {{relic:PAELS_LEGION}}는 이미 후보에서 빠져 있습니다. 휴식 장소에서 부화시켜 얻는 {{relic:BYRDPIP}}도 이벤트 반려동물이라 이 상태는 그대로 유지됩니다.

## 입력하는 값은 그때의 전제입니다

RT2에서 목표는 제시받고 싶은 유물입니다. {{relic:PAELS_CLAW}}, {{relic:PAELS_TOOTH}}, {{relic:PAELS_LEGION}}의 등장 조건은 파엘을 만날 때의 전제입니다. ‘가능’에 체크하면 실제 후보에 들어갈 뿐 꼭 그 유물을 뽑으라는 뜻은 아닙니다. {{relic:PAELS_LEGION}}를 찾지 않더라도 알을 갖고 있다면 전제에 반영해야 합니다. 목표와 전제의 차이는 [[ancient]], 공통 난수 원리는 [[why-predictable]]을 참고하세요.
