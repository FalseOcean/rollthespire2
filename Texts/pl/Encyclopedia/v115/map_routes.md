# Trasy na mapie — wystarczy jedna czy liczą się wszystkie?

„Chcę trasę z 5 elitarnymi przeciwnikami” i „Niezależnie od drogi chcę najwyżej 1 ognisko i 3 elitarnych przeciwników” to dwa rodzaje wymagań. W pierwszym przypadku wystarczy znaleźć jedną drogę, w drugim trzeba sprawdzić każdą. Liczymy tu pełne trasy od startu do bossa. Tych 5 elitarnych przeciwników może być rozrzuconych po całej drodze.

## Minimum, maksimum i kierunek porównania

**Gwarantowana liczba (Guaranteed)** to najmniejsza wartość ze wszystkich pełnych tras, a **osiągalne maksimum (Reachable Max)** to największa. Dopiero po dodaniu „co najmniej” lub „co najwyżej” wiadomo, czy wymaganie dotyczy jednej trasy, czy wszystkich.

| Warunek | Co oznacza w praktyce |
| --- | --- |
| `Gwarantowana liczba ≥ K` | Każda trasa przechodzi przez co najmniej K wskazanych pól |
| `Gwarantowana liczba ≤ K` | Istnieje trasa przez co najwyżej K wskazanych pól |
| `Osiągalne maksimum ≥ K` | Istnieje trasa przez co najmniej K wskazanych pól |
| `Osiągalne maksimum ≤ K` | Każda trasa przechodzi przez co najwyżej K wskazanych pól |

Dla trasy z 5 elitarnymi przeciwnikami ustaw „Osiągalne maksimum elitarnych przeciwników co najmniej 5”. Jeśli niezależnie od drogi chcesz najwyżej 1 ognisko i 3 elitarnych przeciwników, ustaw ich osiągalne maksima odpowiednio na co najwyżej 1 i co najwyżej 3.

W trybie podstawowym możesz wybrać po jednym celu liczbowym dla trasy w każdym akcie i podać minimalną liczbę elitarnych przeciwników, ognisk lub znaków zapytania. Opcja „Wszystkie trzy akty” dodaje osiągalne maksima pól tego samego rodzaju z trzech aktów na jednym ziarnie. Możesz ją łączyć z celami dla poszczególnych aktów.

## Kilka rodzajów pomieszczeń na jednej trasie

Na jednej mapie może być trasa z 5 elitarnymi przeciwnikami i inna z 4 ogniskami. Nawet jeśli oba osiągalne maksima spełniają warunki, pozostaje pytanie, czy te pomieszczenia da się odwiedzić po drodze razem. Żeby postawić wymagania jednej trasie, wybierz akt i otwórz „Zaawansowane rysowanie”. Trasę podzieloną na grupy przyjmujemy jako cel dla tego aktu. Wciąż możesz równocześnie sprawdzać właściwości mapy.

Załóżmy, że chcę odwiedzić handlarza, pokonać dwóch elitarnych przeciwników i dopiero potem dotrzeć do ogniska, ale kolejność handlarza i przeciwników jest mi obojętna. Przeciągam pole handlarza i dwa pola elitarnych przeciwników, zaznaczam je ramką jako jedną grupę, a ognisko umieszczam osobno za nimi. Dopiero po odwiedzeniu wszystkich trzech pomieszczeń z pierwszej grupy kolejne ognisko może spełnić warunek drugiej grupy. Po drodze mogą się pojawić zwykłe walki, znaki zapytania i inne pomieszczenia. Dwaj elitarni przeciwnicy wymagają dwóch odrębnych pól. Obowiązkowa zwykła walka na początku i stałe ognisko przed bossem nie zastępują ręcznie narysowanych pól. Skrzynie nie biorą udziału w ustalaniu kolejności. Po znalezieniu ziarna w wynikach możesz zobaczyć trasę spełniającą te warunki.

## Nieuniknione zwykłe walki na początku

Ta właściwość podaje, ilu kolejnych zwykłych walk na początku nie da się ominąć. Wartość 6 oznacza, że niezależnie od wybranej odnogi najpierw musisz przejść przez sześć pomieszczeń ze zwykłymi walkami. Seria kończy się przy pierwszym pomieszczeniu innego rodzaju na trasie.
