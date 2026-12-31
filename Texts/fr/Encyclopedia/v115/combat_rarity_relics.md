# Récompenses de combat, cartes rares et reliques qui changent la donne

Pourquoi les cartes rares se font-elles si discrètes lors des premiers combats ordinaires ? Et pourquoi les récompenses suivantes changent-elles quand on prend le Moulin à prières ? Chaque fois que le jeu génère une carte de récompense ordinaire, il tient compte de sa rareté pour calculer les chances de la suivante.

## Le correctif de rareté

| Paramètre | A0 à A6 | A7+ |
| --- | --- | --- |
| Chances de base d’une rare en combat ordinaire | 3 % | 1,49 % |
| Hausse après chaque carte non rare | +1 point de pourcentage | +0,5 point de pourcentage |
| Correctif initial / retour après une rare | -5 % | -5 % |
| Plafond du correctif | +40 % | +40 % |

Pour chaque carte de récompense ordinaire, le jeu tire d’abord la rareté, puis choisit la carte. Les chances d’une rare correspondent au taux de base augmenté du correctif actuel. Prenons l’A0 juste après une remise à zéro du compteur. Avec 3 % auxquels on ajoute -5 %, on reste sous zéro. Aucune des trois cartes du lot ordinaire ne peut donc être rare. Chaque carte non rare relève le correctif de 1 point de pourcentage. Après trois cartes, la suivante a 1 % de chances d’être rare. Si la première carte d’un lot est rare, les deux autres utilisent aussitôt le correctif réinitialisé. Même chose si vous passez le lot sans prendre de carte.

Les boss ont leur propre règle. Ceux qui donnent une récompense de cartes de combat proposent directement des cartes rares et ramènent aussi le correctif à -5 %.

## {{relic-icon:PRAYER_WHEEL}} et le Bonbon durable

{{relic:PRAYER_WHEEL}} ajoute un lot entier de trois cartes après un combat de monstres ordinaire. Ce lot suit les règles habituelles du combat ordinaire, reprend le flux Rewards là où il en était, lit le même correctif de rareté et le met à jour à son tour.

Lorsque {{relic-icon:LASTING_CANDY}} se déclenche, il ajoute une carte Pouvoir à la récompense, faisant passer le lot de trois à quatre cartes. En combat ordinaire, ce Pouvoir utilise directement le taux de base, soit 3 % d’A0 à A6 et 1,49 % en A7+. Il peut donc être rare même quand les trois cartes ordinaires n’ont aucune chance de l’être. Il puise dans Rewards mais laisse le correctif ordinaire intact, quelle que soit sa rareté.

{{relic:WING_CHARM}} choisit une carte parmi celles de la récompense qui peuvent recevoir l’enchantement Célérité et l’enchante. Dès qu’une carte convient, ce choix utilise votre propre flux Rewards. La récompense suivante reprend donc à une autre position.

## {{relic-icon:WHITE_BEAST_STATUE}} et les chances d’obtenir une potion

En combat ordinaire, les chances d’obtenir une potion commencent à 40 %. Rien au premier combat ? Elles passent à 50 % pour le suivant. Une potion au premier combat ? Elles descendent à 30 %. À chaque tirage suivant, elles montent de 10 points de pourcentage si aucune potion ne tombe et baissent d’autant dans le cas contraire.

{{relic:WHITE_BEAST_STATUE}} accorde directement une récompense de potion. Le jeu saute le tirage qui décide de sa présence et conserve les chances précédentes. Il tire ensuite quand même la rareté et l’identité de la potion.

## Quels effets RT2 prend-il en compte ?

Regardez d’abord ce que vous avez réellement obtenu avec ce départ chez Neow. Par exemple, {{relic-icon:SMALL_CAPSULE}} peut donner {{relic:PRAYER_WHEEL}}. Vous pourriez aussi obtenir {{relic-icon:NEOWS_BONES}}, prendre {{relic-icon:LARGE_CAPSULE}} et y trouver {{relic:LASTING_CANDY}}. Ou encore tirer {{relic:WHITE_BEAST_STATUE}} dans une capsule.

La recherche applique à la suite des récompenses les effets modélisés des reliques dont vous disposez à l’issue du départ. En solo, par exemple, si une capsule contient le Moulin à prières, son lot supplémentaire compte même si vous n’aviez rien précisé sur le contenu de la capsule. Si RT2 ne peut pas déterminer l’effet du départ sur une récompense, le résultat concerné reste non confirmé. Pour les effets qui se déclenchent dès l’obtention d’une relique, voir [[neow-capsule]].

Si vous demandez seulement que le Moulin à prières figure dans la suite des reliques à venir, vous cherchez une occasion de l’obtenir plus tard. Les premiers combats tiennent toujours compte des reliques réellement en votre possession au départ.

## Les conditions de combat de {{card:THE_HUNT}}

Quand {{card:THE_HUNT}} tue un ennemi et déclenche son effet, elle ajoute elle aussi un lot de trois cartes. On connaît les règles de génération de ce lot. En revanche, il faut encore piocher la carte, la jouer et tuer un ennemi avec elle en combat. Le filtre de récompenses de RT2 calcule la suite en supposant que cette récompense supplémentaire n’a pas eu lieu.
