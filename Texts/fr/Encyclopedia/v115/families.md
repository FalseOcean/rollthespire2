# Les familles, ou comment regrouper les calculs liés

À long terme, j’aimerais que toute demande de graine qu’un joueur sait décrire puisse un jour se traduire par une fonction efficace, fiable et simple à utiliser. Pour y parvenir, je m’efforce de formuler ces demandes en conditions précises, puis de les compiler en calculs de filtrage exécutables à grande vitesse. Il faudra suivre durablement les mécaniques du jeu et les besoins des joueurs, entretenir, compléter et optimiser tout cela au fil du temps. Les familles sont une façon d’organiser ces calculs pour avancer pas à pas vers cet objectif.

## Une seule graine, beaucoup de questions

Un joueur peut vouloir commencer avec une relique précise, voir une certaine carte dans les premiers combats, obtenir un résultat particulier lors d’un événement et, avec tout ça, avoir une carte du monde à son goût. Réunir ces exigences, c’est formuler une demande de recherche de graines.

À partir de la graine, le filtre reconstitue les processus aléatoires nécessaires pour répondre à ces questions. Un résultat peut ne demander qu’un tirage, un autre la génération de plusieurs récompenses d’affilée. Parfois il faut mélanger une liste, parcourir les candidats ou, pour la carte, générer puis réorganiser les chemins. Les méthodes et les coûts de calcul varient.

Certains travaux sont en revanche étroitement liés. On peut préparer ensemble leurs hypothèses, continuer à faire avancer un même générateur et évaluer plusieurs cibles en un seul calcul. Je regroupe ces observations et ces calculs apparentés en une famille pour les traiter ensemble.

Pour délimiter les familles, je tiens compte des hypothèses communes, des tirages consommés, du coût des calculs et du sens concret des actions en jeu. Les rubriques de l’interface ne correspondent donc pas forcément chacune à une famille. Par exemple, les offres de Neow, le contenu des capsules et le total des transformations de différentes origines peuvent relever de familles distinctes. À l’inverse, les reliques des boutiques et l’examen des autres sacs de reliques peuvent être réunis dans la famille des reliques.

## Savoir précisément où optimiser

Les familles permettent aussi d’organiser très simplement l’optimisation. On peut analyser le travail nécessaire à une famille, puis y préparer et y mettre en œuvre les améliorations.

Quelles hypothèses préparer à l’avance ? Comment éviter de refaire les mêmes calculs aléatoires ? Quels candidats éliminer plus tôt ? Comment répartir au mieux tel travail sur CPU ou GPU ? Pour chaque question, on sait où chercher.

Il devient alors plus facile de voir quels calculs on a évités dans une famille et combien de temps on a gagné. Plusieurs combinaisons de filtres qui utilisent le même calcul peuvent profiter du progrès. Quand une famille devient plus avantageuse, l’ordre d’exécution peut aussi en tenir compte pour les recherches suivantes.

Ces unités de travail bien délimitées permettent donc de poursuivre l’optimisation sur la durée. Aussi complexe soit une condition, on peut d’abord revenir à sa famille pour examiner ce que le calcul exige réellement et ce qu’il reste intéressant d’améliorer.

## Partager les exigences connues à l’avance et garder les calculs par graine aussi indépendants que possible

Les résultats des différentes familles sont bien sûr liés. Commencer avec le Moulin à prières change les récompenses de combat suivantes. La relique d’une capsule peut elle aussi influer sur les calculs ultérieurs.

Si vous avez expressément demandé d’obtenir le Moulin à prières au départ, cette hypothèse est connue avant même le lancement de la recherche. La famille des récompenses de combat peut préparer ses calculs en supposant que vous le possédez. Celle de Neow vérifie que la graine permet vraiment ce départ. Chacune doit toujours faire avancer correctement les générateurs dont elle a besoin.

On peut ainsi tenir compte de la demande entière pendant la préparation des entrées, tout en gardant les calculs par graine aussi indépendants que possible. À partir de la même graine et des hypothèses préparées, chaque famille reconstitue l’état qui lui est nécessaire. Entre familles ordinaires, ce sont surtout les identifiants des graines retenues qui circulent.

Cela laisse aussi une marge de manœuvre dans l’ordre d’exécution. Puisque le calcul des récompenses de combat sait déjà que vous devez obtenir le Moulin à prières, il n’a pas à attendre systématiquement le verdict de la famille de Neow pour chaque graine à seule fin d’apprendre ce détail. À l’arrivée, il faut toujours qu’une même graine et un seul ensemble de choix compatibles satisfassent la demande entière.

## Que contient la capsule et jusqu’où faut-il pousser le calcul ?

Vous pouvez aussi demander de prendre une capsule au départ sans avoir la moindre préférence pour la relique qu’elle contient. Pour filtrer ensuite les récompenses de combat, il faut savoir ce que la capsule de cette graine donne réellement. En solo, même si vous n’avez pas cité le Moulin à prières dans vos critères, le recevoir change le nombre de lots de cartes. Ce sont les questions posées par les conditions suivantes qui déterminent quelles informations sur vos prises seront nécessaires. Voir [[combat-rarity-relics|Cartes rares et reliques de récompense]].

C’est aussi pourquoi une famille peut rejouer une opération précédente. Une prise bien définie peut relier plusieurs étapes du calcul. Parfois, connaître le nombre de pas du flux aléatoire suffit. Parfois il faut générer toute l’offre pour savoir quel résultat utiliser ensuite. Les conditions que vous avez déjà précisées peuvent servir à préparer ces calculs.

## Que vérifier d’abord ? Le coût et le pouvoir d’élimination

Avec ces familles, une graine passe les filtres par étapes. Les candidats dont on sait déjà qu’ils ne conviennent pas sortent au plus tôt. Les familles suivantes ne traitent que ceux qui restent.

Un filtre très sélectif ne mérite pourtant pas forcément de passer en premier. Imaginons que A coûte 1 unité de calcul par graine et en élimine 90 %, tandis que B coûte 10 unités et en élimine 99 %. Dans le cas simple où les deux sont indépendants et où le coût par graine reste à peu près stable, il revient moins cher de laisser A écarter la majorité des candidats, puis de réserver B à la petite fraction restante.

On peut écrire la relation ainsi.

```text
c = coût de traitement d’une entrée à une étape
s = proportion retenue
1-s = proportion éliminée

Coût par élimination = c / (1-s)
```

Plus ce nombre est petit, moins on s’attend à dépenser de calcul pour éliminer un candidat et plus il est intéressant de passer tôt. Le planificateur (Planner) peut s’appuyer sur ces données pour déterminer l’ordre progressivement. Les conditions complexes et l’optimisation concrète des calculs restent surtout du ressort de chaque famille.

En pratique, il faut aussi tenir compte des conditions déjà franchies, de la différence entre une plage d’entrée complète et des candidats clairsemés ainsi que des limites des traitements combinés existants. Ce modèle simple vise un ordre raisonnable et suffisant. Il ne promet pas l’optimum global pour toutes les corrélations entre conditions et tous les appareils.

## Des estimations et des vérifications au service de la recherche

Évaluer le coût des familles doit avant tout aider la recherche à bien placer les calculs avantageux et à profiter rapidement des nouvelles optimisations. Une estimation grossière mais étayée peut suffire. L’absence d’un coût estimé ne doit pas à elle seule bloquer une recherche réalisable.

La probabilité des conditions, le taux de rétention d’une famille et le temps restant estimé (ETA) ont chacun leur usage. La rareté de la demande complète peut être très différente de la part des candidats qu’une famille peut éliminer tôt. Quant au temps d’attente, il dépend aussi du plan d’exécution choisi. On peut encore améliorer l’ETA, mais elle sert d’abord de repère. Pour la préciser, il serait excessif d’exiger que chaque combinaison de conditions et de réglages ait déjà fait l’objet d’une évaluation.

Après le filtrage rapide des familles, les graines restantes passent encore une vérification finale de la demande complète et des hypothèses déclarées. Seuls les résultats dont on peut confirmer la conformité portent la mention « Confirmé ». Les candidats non confirmés gardent leur propre état. Si vous activez volontairement le [[map-generation|filtrage rapide avec pertes de la carte]], certaines graines peuvent échapper à la recherche en chemin. Les graines restantes sont vérifiées comme d’habitude sur la carte complète.

Les familles nous donnent des unités de travail durables pour le calcul et l’optimisation, et permettent d’exprimer clairement ces compromis. À mesure que les mécaniques du jeu et les demandes des joueurs se multiplieront, je continuerai de compléter et d’améliorer ces familles pour que toujours plus de vos idées deviennent des critères vraiment utiles.
