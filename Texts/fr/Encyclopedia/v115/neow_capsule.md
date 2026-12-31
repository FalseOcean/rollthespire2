# Capsules, contenu, sacs de reliques et ordre de prise

{{relic-icon:SMALL_CAPSULE}} propose une relique en récompense. {{relic-icon:LARGE_CAPSULE}} donne directement deux reliques l’une après l’autre, puis ajoute une Frappe et une Défense de base de votre personnage. Les deux capsules peuvent venir directement de Neow ou de {{relic:NEOWS_BONES}}.

## Comment le contenu est-il généré ?

Le jeu tire la rareté de la relique avec le **générateur de récompenses du joueur (Rewards RNG)**, puis prélève une relique admissible à l’avant du sac actuel de cette rareté. Les probabilités habituelles sont de **50 %** pour une commune, **33 %** pour une inhabituelle et **17 %** pour une rare. Si le sac est épuisé ou si des candidats sont inadmissibles, les règles de poursuite du tirage dans les sacs s’appliquent. Voir [[why-predictable]] pour les principes communs du hasard.

Prendre une capsule consomme des reliques du sac. Le sac initial de l’analyse de graine indique l’ordre avant cette prise. Lorsque vous filtrez votre suite personnelle de reliques en précisant directement une capsule, RT2 retire les reliques nommées dans vos conditions. Si vous laissez libre la relique qui accompagne le Cataplasme dans les Osselets et que la vérification retient une capsule, le calcul se poursuit avec les reliques réellement obtenues lors de ce départ. Voir [[relics|Suites de reliques]].

## L’ordre des prises dans les Osselets

Supposons que les Osselets donnent **{{relic:KALEIDOSCOPE}} + une capsule**. En prenant d’abord {{relic:KALEIDOSCOPE}}, vous utilisez le générateur Rewards pour produire les cartes. La capsule tire ensuite la rareté à partir de ce nouvel état du générateur. Dans l’ordre inverse, le jeu génère d’abord les reliques de la capsule. Les contenus peuvent donc différer selon l’ordre.

L’ordre compte lorsque le premier effet modifie l’état aléatoire, le sac de reliques ou le deck que consulte le suivant. Un tirage aléatoire quelconque ne décale pas forcément le résultat de la capsule.

## Hypothèses de prise et effets ultérieurs

RT2 peut chercher des reliques précises dans les capsules proposées directement ou via les Osselets, en respectant l’ordre de prise correspondant. **En jeu, vous pouvez passer la récompense de {{relic:SMALL_CAPSULE}}. Les filtres qui portent sur son contenu supposent que vous la prenez.** Les deux reliques de {{relic:LARGE_CAPSULE}} sont obtenues directement. Les cartes de base ne sont ajoutées qu’une fois les effets des deux reliques résolus.

Les effets automatiques à l’obtention d’une relique peuvent aussi influer sur les récompenses suivantes. {{relic-icon:WHETSTONE}} et {{relic-icon:WAR_PAINT}} améliorent des cartes. Lorsque vous filtrez la malédiction finale des Osselets, précisez les reliques que vous comptez prendre. Voir [[neow-bones-curse]] et [[combat-rarity-relics]].
