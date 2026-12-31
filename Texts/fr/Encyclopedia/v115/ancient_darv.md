# Darv, sa répartition entre les actes et ses offres de reliques

Dans le jeu de base en version 0.115.0, Darv est le seul Ancien commun à plusieurs actes. Il peut apparaître à l’acte II ou III. **L’affecter à un acte l’ajoute simplement à la liste des Anciens possibles de cet acte. Rien ne garantit que vous le rencontrerez.** Les probabilités ci-dessous supposent que tout est débloqué dans le jeu de base. Voir [[default-environment]].

## Après l’affectation, il reste à tirer l’Ancien

La génération du monde traite les actes II et III dans l’ordre. Le jeu décide d’abord s’il affecte Darv à l’acte II. Dans le cas contraire, il décide s’il l’affecte à l’acte III. Dès qu’il est affecté, Darv quitte la liste commune et ne peut plus rejoindre un acte ultérieur.

| Résultat | Probabilité d’affectation | Probabilité finale de rencontre |
| --- | --- | --- |
| Acte II | 1/2 | Environ 1/8 |
| Acte III | 1/4 | Environ 1/16 |
| Aucun des deux actes | 1/4 | — |

Par exemple, si Darv est affecté à l’acte II, il rejoint Orobas, Paël et Tezcatara. Le jeu tire ensuite parmi ces quatre candidats l’Ancien que vous rencontrerez réellement.

## Les reliques des deux actes

Les deux actes ont sept reliques de base en commun.

- {{relic:ASTROLABE}}
- {{relic:BLACK_STAR}}
- {{relic:CALLING_BELL}}
- {{relic:EMPTY_CAGE}}
- {{relic:PANDORAS_BOX}}
- {{relic:RUNIC_PYRAMID}}
- {{relic:SNECKO_EYE}}

Si un modificateur de partie vide le deck du joueur, {{relic:PANDORAS_BOX}} est indisponible.

L’acte II ajoute {{relic:ECTOPLASM}}, {{relic:SOZU}}, {{relic:PHILOSOPHERS_STONE}} et {{relic:VELVET_CHOKER}}, soit en général **11 reliques ordinaires possibles**. À l’acte III, {{relic:ECTOPLASM}} et {{relic:SOZU}} disparaissent, tandis que {{relic:PHILOSOPHERS_STONE}} et {{relic:VELVET_CHOKER}} restent, soit en général **9 reliques**.

## Le mélange et la branche de {{relic:DUSTY_TOME}}

Le jeu choisit d’abord une relique dans chaque groupe, puis mélange les reliques obtenues. Dans le jeu de base, chaque groupe ne contient qu’une relique, mais le choix aléatoire a quand même lieu. Il fait avancer le générateur propre à l’événement de Darv. Pour prédire le résultat, il faut reproduire ces appels.

Deux issues ont ensuite les mêmes chances de se produire. Le jeu peut **garder les trois premières reliques** ou **garder les deux premières et mettre {{relic:DUSTY_TOME}} en troisième position**. {{relic:DUSTY_TOME}} échappe au mélange ordinaire et a donc directement **1/2** de chances d’apparaître. On peut le voir aux côtés de deux reliques ordinaires précises, mais il ne reste plus de place pour une troisième.

S’il y a n reliques ordinaires admissibles, la probabilité d’en voir une précise est la moyenne des deux branches, soit **(3/n + 2/n) ÷ 2 = 5/(2n)**. Par défaut, cela donne environ **22,7 %** à l’acte II et **27,8 %** à l’acte III. Si l’on retire des reliques comme {{relic:PANDORAS_BOX}}, il faut refaire le calcul.

## Jusqu’où RT2 peut-il vérifier ?

Dans RT2, vous pouvez préciser l’acte où vous voulez rencontrer Darv et exiger une relique ou plusieurs reliques dans la même offre. Lorsque {{relic:DUSTY_TOME}} figure dans l’offre, le jeu prépare aussi son contenu à partir du générateur de récompenses du joueur actuel (Rewards RNG) et des cartes d’Ancien admissibles. **Filtrer la présence du grimoire dans l’offre ne filtre pas les cartes qu’il contient.** Voir [[why-predictable]] pour les principes communs du hasard et [[ancient]] pour distinguer identité, conditions d’apparition et offres.

Après avoir choisi {{relic:ASTROLABE}} ou {{relic:PANDORAS_BOX}}, vous pouvez aussi préciser les résultats des transformations. L’article [[transform|Combinaisons de transformations]] explique comment les cibles, leur nombre et les transformations précédentes influent sur le résultat.
