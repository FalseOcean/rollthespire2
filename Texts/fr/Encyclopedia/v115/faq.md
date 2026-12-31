# FAQ et vérification des résultats

## Pourquoi une même graine donne-t-elle des résultats différents ?

Commencez par vérifier la version du jeu, le personnage et les déblocages. En multijoueur, vérifiez aussi votre place. En cours de partie, regardez ensuite quels flux aléatoires ont avancé, ce qui reste dans les listes de candidats et les choix pertinents que vous avez faits. Voir [[why-predictable|Principes de la prédiction]].

## Jusqu’où peut-on reproduire un résultat confirmé ?

« Confirmé » porte sur les conditions de cette recherche. Par exemple, si vous cherchez les Osselets et une carte précise, l’ordre des prises et les cartes choisies dans le résultat vous permettent de réunir ces conditions en un même départ. Si vous sautez la vérification finale ou si le modèle ne peut pas conclure, la graine reste « Non confirmée ». Cet état est enregistré dans les favoris. Voir [[default-environment|Environnement par défaut]].

## J’ai filtré un événement. Pourquoi ne l’ai-je pas rencontré au point d’interrogation ?

La file donne l’ordre des événements possibles après prise en compte des conditions connues. Quand vous entrez dans un point d’interrogation, le jeu détermine d’abord le type de salle. Si c’est un événement, il reste à voir lesquels remplissent les conditions sur le moment et lesquels vous avez déjà rencontrés. Voir [[event-appearance|Apparition des événements]].

## Des récompenses « consécutives » imposent-elles d’enchaîner les combats ?

Ce qui compte, c’est de pouvoir poursuivre le calcul avec le même flux et les mêmes règles de récompense. Si vous vous reposez simplement à un feu entre deux combats, cela reste possible. En revanche, si un événement génère entre-temps un lot de cartes au choix, la position du générateur au prochain combat peut changer. Voir [[combat|Récompenses de combat]] et [[combat-neow|Point de départ des récompenses]].

## Les cartes incolores et les reliques exclusives aux boutiques changent-elles ensemble ?

Elles suivent deux progressions distinctes. Les cartes incolores utilisent le flux des boutiques et les reliques exclusives viennent du sac correspondant. Le faux Marchand fait avancer le flux des boutiques pour fixer ses prix. La position réservée à la relique exclusive d’une boutique ordinaire ne sert qu’à la génération de son stock. Voir [[shop-stability|État des boutiques]] et [[relic-shop-consumption|Sac des reliques de boutique]].

## Puis-je transformer une autre carte lors d’un événement ?

Pour retrouver la carte du résultat, conservez la carte de départ prévue dans vos conditions, puis choisissez la branche et la carte d’origine correspondantes à l’événement. En prenant une carte nouvellement acquise à la place, vous risquez même de changer la liste des résultats possibles. Voir [[event-transform-results|Transformations des événements]] et [[transform|Combinaisons de transformations]].

## En multijoueur, changer de place ou d’ordre de prise a-t-il un effet ?

La place change le point de départ de votre générateur personnel. Si deux joueurs choisissent les Osselets, chacun peut prendre ses reliques de son côté. Ce qui peut changer le résultat de votre deuxième relique, c’est laquelle des deux vous prenez en premier. Pour un état collectif comme le sac commun des coffres, il faut aussi regarder ce que chacun a réellement pris auparavant. Voir [[multiplayer|Départ en multijoueur]] et [[multiplayer-shared|Conditions partagées]].

## Puis-je utiliser RT2 si mes déblocages, ma version ou mes mods diffèrent ?

Réglez la recherche selon vos déblocages et vos découvertes réels. L’effet d’une version ou d’un mod sur les résultats dépend des mécaniques qu’il modifie parmi celles qu’utilise votre recherche. Voir [[default-environment|Environnement par défaut]] et [[mods|Mods]].

## Ma cible ne figure pas dans la Sphère de cristal. Est-elle inaccessible ?

Vérifiez d’abord si le calcul est terminé. En pause, vous pouvez reprendre la recherche. Changer de cible relance aussi la vérification. Voir [[crystal-assistant|Assistant de la Sphère de cristal]].

## Quand signaler un problème avec le programme ?

Vous pouvez signaler un plantage, un problème d’interface ou de recherche, ou tout écart avec vos résultats en jeu. Exportez l’archive des journaux depuis « Vos retours ». Joignez si possible la graine, la configuration et vos actions réelles. On retrouvera plus facilement l’étape en cause.

## Que sont les notes de développement ?

Les notes de développement accompagnent la version actuelle du mod. Pour l’historique complet, consultez les notes de publication Steam et le CHANGELOG du projet. Pour les mécaniques du jeu, retrouvez les articles correspondants à partir du [[reading-guide|guide de lecture]].
