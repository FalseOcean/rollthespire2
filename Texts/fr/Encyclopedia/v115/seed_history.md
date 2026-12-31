# Les graines, que cherchons-nous au juste ?

Quand on parle d’une « graine », on voit en général quelque chose qui ressemble à ceci.

> [[seed:001W48N6QUWB]]

Une suite de caractères, tout simplement.

On a vite fait de se dire que

> deux chaînes différentes donnent deux parties différentes,
> et qu’en essayant toujours plus de chaînes, on finira bien par trouver toujours plus de résultats.

Mais quand on se lance vraiment dans la création d’un outil de recherche de graines, on découvre que les choses sont un peu plus curieuses que ça.

## Quelle taille fait une graine, au juste ?

STS2 génère par défaut des graines de **12 caractères**. Les graines naturelles de RT2 suivent les mêmes règles.

Chaque position prend l’un des **34 caractères de référence**. Quand on recopie une graine, on peut facilement confondre des caractères comme

> `O` et `0`, `I` et `1`.

Pour l’éviter, le jeu convertit la saisie en majuscules, remplace `O` par `0` et `I` par `1`, puis retire les espaces en début et en fin de chaîne.

Cela dit, **le format généré par défaut ne couvre pas tous les formats acceptés à la saisie**. Le champ de graine personnalisée du jeu accepte aussi des textes de longueur différente. Vous n’êtes pas limité à ces 12 caractères.

Pour ces seuls 12 caractères, on obtient

> **34¹² ≈ 2,386 × 10¹⁸**

soit environ

> **2,38 milliards de milliards de chaînes de caractères.**

C’est déjà énorme. On parle ici des combinaisons que permet le format. Lors de la génération automatique, le jeu filtre en plus les mots indésirables.

Seulement, le jeu ne se sert pas directement de ces 12 caractères pour produire chaque résultat aléatoire.

Il reste une étape.

## Derrière la graine, il y a un hachage

Le jeu applique une fonction de hachage au texte normalisé de la graine pour le convertir en un nombre interne.

Pour les graines ordinaires, il utilise xxHash64 et obtient une valeur racine interne sur **64 bits**.

L’espace des valeurs racines internes compte donc

> **2⁶⁴ ≈ 1,845 × 10¹⁹**

valeurs possibles.

Et là, il y a un rapport que je trouve très intéressant.

> **L’espace des valeurs racines sur 64 bits est en réalité plus grand que celui des textes de graines standard de 12 caractères.**

`34¹²` ne représente qu’environ **12,94 %** de `2⁶⁴`. Même si chaque chaîne standard correspondait à une racine différente, ce serait le maximum qu’on pourrait couvrir. En cas de collisions de hachage, la couverture réelle est encore plus faible.

Il existe donc des valeurs racines sur 64 bits auxquelles ne correspond aucune graine standard de 12 caractères.

Autrement dit,

> **le jeu abrite un « univers de points de départ du hasard » plus vaste que l’espace des textes de graines standard. Ce format ne permet d’en atteindre qu’une partie.**

Cela ne veut pas dire que tous les textes acceptés par le champ de graine personnalisée du jeu sont eux aussi limités à ces 12,94 %. Mais pour savoir qu’un grand nombre de racines n’ont pas de graine standard de 12 caractères correspondante, il suffit de comparer la taille des deux espaces.

RT2 peut calculer la valeur racine à partir du texte de la graine, ou chercher d’abord une valeur racine adaptée à vos conditions puis un texte que le jeu accepte.

Supposons que je veuille obtenir « Attiser les flammes » avec « Nouvelle page » chez Neow. Je peux essayer chaque graine ou commencer par les parties où la première transformation donne « Attiser les flammes », puis vérifier que Neow propose « Nouvelle page » et que les autres conditions sont réunies.

Pour une graine naturelle, il faut encore trouver une écriture de 12 caractères que le jeu puisse générer au hasard. En mode Pro, la [[searching|plage étendue]] autorise des textes plus longs et donne accès à des parties jusque-là inaccessibles.

Des textes différents peuvent tout de même donner le même hachage. À version, configuration et actions pertinentes identiques, ils peuvent donc partir du même état aléatoire et produire les mêmes résultats sur les points concernés. Pour la relation entre état aléatoire et actions, vous pouvez poursuivre avec [[why-predictable]].

## Que fait le filtre, au juste ?

J’aime beaucoup imaginer l’ensemble des textes de graines comme un ciel étoilé.

Chaque graine qu’on peut saisir est une étoile. Certaines étoiles portent des noms différents et peuvent pourtant mener au même point de départ.

La plupart du temps, la question qui nous intéresse n’est pas

> « Qu’y a-t-il sur cette planète, dans les moindres détails ? »

On a simplement une demande.

> « Aide-moi à repérer dans tout ce ciel les étoiles qui ont telle particularité. »

Voilà le rôle du **filtre**.

Par exemple,

> il faut que j’obtienne une relique précise de Neow au départ,
> que {{relic:NEOWS_BONES}} propose deux reliques bien précises,
> que {{relic:LEAFY_POULTICE}} donne une carte particulière par transformation,
> que l’acte I ait tel boss.

Le filtre prend les graines l’une après l’autre, reconstitue la seule partie de l’état aléatoire dont la condition a vraiment besoin, puis demande

> **« Ça correspond ? »**

S’il peut établir que la réponse est non, il passe immédiatement à la graine suivante. S’il ne peut pas encore trancher, il garde la graine pour les vérifications ultérieures.

C’est aussi pour ça que des conditions apparemment très complexes peuvent se filtrer à toute vitesse.

Prenez par exemple

> Neow → {{relic:NEOWS_BONES}} → {{relic:LEAFY_POULTICE}} → transformation précise

Pour le joueur, c’est déjà toute une chaîne de conditions.

Mais elles interviennent toutes très tôt, et la portion d’historique aléatoire à reconstituer est très courte. Pour les choix précis et les hypothèses de transformation, voir [[neow-offer]] et [[neow-transform]].

L’ordinateur a tout juste eu le temps de « poser le pied » sur l’étoile qu’il sait déjà si c’est celle que nous cherchions.

## L’outil de prédiction fait autre chose

L’outil de prédiction, lui, a devant lui

> **une graine déjà choisie.**

La question n’est plus

> « Est-ce qu’elle remplit les conditions ? »

On commence à se demander

> « Qu’est-ce qu’elle contient au juste, cette graine ? »

Si filtrer, c’est chercher des étoiles dans le ciel, prédire revient plutôt à

> **se poser pour de bon sur cette étoile et partir à sa découverte.**

En arrivant, on voit facilement beaucoup de choses.

Par exemple,

> ce que propose Neow,
> l’identité du boss,
> l’ordre initial des sacs de reliques,
> l’allure de la carte.

Ces informations sont déjà en grande partie fixées au départ. Pas besoin d’aller bien loin pour les prédire.

Mais si l’on poursuit avec la question

> **« Quelles cartes rares me seront proposées après le boss de l’acte I ? »**

les choses changent du tout au tout.

Pour connaître cette récompense, la seule formule

> Graine + Boss

ne suffit pas.

Avant d’atteindre le boss, vous aurez peut-être déjà reçu de nombreuses récompenses de combat. Elles font avancer au fur et à mesure le générateur Rewards concerné. Pour sa récompense habituelle de cartes rares, le boss donne directement des cartes rares. Le correctif accumulé avec les récompenses ordinaires ne s’y applique pas tel quel. En revanche, les tirages consommés auparavant influent toujours sur les cartes rares précises qui sortiront.

Le chemin que vous empruntez, le nombre de combats que vous livrez, les récompenses supplémentaires que vous déclenchez ou non en route, les reliques qui modifient les récompenses que vous obtenez ou non…

Tout cela peut changer les cartes qui vous attendent après le boss. Pour les hypothèses relatives aux récompenses, voir [[combat]].

Pour répondre, l’outil de prédiction ne peut donc pas simplement « sauter à la fin de l’acte I pour jeter un œil ».

Il a besoin de savoir

> **comment vous en êtes arrivé là.**

### Plus on prédit loin, plus c’est l’historique qui coûte cher

La difficulté de prédire un résultat ne dépend donc pas uniquement de

> sa distance par rapport au début de partie.

Ce qui compte davantage, c’est

> **la quantité d’informations à établir sur les états antérieurs pour obtenir ce résultat.**

Un résultat qui se produit très tard, mais qui utilise un générateur aléatoire indépendant, peut être très facile à prédire.

À l’inverse, une récompense de l’acte I qui dépend de l’état accumulé tout au long du chemin peut être très difficile à annoncer d’emblée.

Aujourd’hui, vous pouvez commencer par consulter ce qu’on sait déjà dans l’[[analysis|analyse de graine]]. Une fois en partie solo, vous pouvez partir de votre état actuel et simuler les gains de l’acte d’après le [[path-prediction|chemin que vous tracez]] et vos choix. Pour ce que vous n’avez pas encore décidé, il faudra toujours attendre votre décision.

## Le filtre trouve-t-il forcément toutes les graines ?

J’aimerais vous aider à trouver au plus vite les graines que vous avez vraiment envie de jouer. Chaque recherche commence par une plage à parcourir. On utilise des critères peu coûteux pour écarter les candidats manifestement incompatibles, puis on vérifie les graines restantes. La mention « Confirmé » indique que le résultat a passé la vérification finale du modèle pour cette recherche. Si les informations manquent pour la terminer ou si vous avez choisi de la sauter, le résultat porte la mention « Non confirmé ».

Prenons une décision concrète. Pour chercher une graine d’après sa carte, vous pouvez activer le « Préfiltre de carte avec pertes ». Il fait un premier tri sur une carte intermédiaire et risque d’écarter tôt des graines dont la carte finale aurait en fait convenu. Si vous voulez préserver ces chances, laissez-le désactivé pour que la recherche s’appuie sur la carte complète. Voir [[map-generation|Génération de la carte]].

Si vous combinez plusieurs critères très rares sans rien trouver en une recherche, commencez par regarder l’étendue parcourue et les hypothèses nécessaires à votre objectif. Prouver qu’il n’existe pas une seule étoile de ce genre dans tout le ciel serait un autre travail. Voir [[reading-guide]] et [[faq]].

## Pourquoi ai-je cessé d’adapter RT2 à la version 0.107 ?

Il y a en fait des raisons techniques et des raisons qui tiennent à l’espace des graines lui-même.

Dans les versions 0.107.1 et 0.108.0 que nous avons vérifiées, la graine aboutit à une **valeur racine sur 32 bits**.

La limite théorique est donc de seulement

> **2³² ≈ 4,29 milliards**

À partir de la version 0.109.0, les graines ordinaires utilisent un hachage sur 64 bits.

On est passé de

> 4,29 milliards

à un espace de valeurs racines internes bien plus vaste.

Pour jouer normalement, 4,29 milliards, c’est déjà beaucoup.

Mais pour un outil comme RT2, où l’on ajoute condition sur condition, on se sent vite à l’étroit.

Imaginez qu’un critère ne se réalise en moyenne

> qu’une fois sur dix millions de points de départ différents.

Ajoutez encore d’autres exigences rares et il risque de ne plus rester beaucoup de chances. Les conditions ne sont pas forcément indépendantes, on ne peut donc pas se contenter de multiplier les probabilités. Mais dans l’ancien espace, limité à environ 4,29 milliards de racines, il est tout à fait concevable

> **qu’il n’y ait aucun résultat dans tout l’espace.**

Allonger le texte de la graine ne permet pas non plus de dépasser cette limite. Les nouvelles versions nous donnent davantage de possibilités à explorer, sans pour autant garantir une solution à toute combinaison de critères.

En parallèle, il y a déjà beaucoup de choses à maintenir dans RT2.

> La recherche sur GPU,
> des prédictions plus complexes pour Neow et les reliques,
> le multijoueur,
> les cartes,
> la compatibilité avec les environnements moddés,
> toujours plus de combinaisons de conditions qui font intervenir plusieurs mécaniques.

Reporter tout cela sur la 0.107 en assurant une compatibilité complète serait très difficile. Il faudrait bien plus que changer une fonction de hachage.

Il faudrait revérifier les interfaces de l’ancien jeu, ses listes de candidats, ses tirages aléatoires et ses mécaniques, les adapter et les entretenir sur la durée.

Assumer tout ce coût de compatibilité et de maintenance pour un espace de graines nettement plus petit, où les combinaisons extrêmes risquent même de n’avoir aucune solution…

> **À mon avis, le jeu n’en vaut plus vraiment la chandelle.**

C’est pour ça que RT2 concentre aujourd’hui l’essentiel de ses efforts sur les versions suivantes.

Cela n’enlève rien à l’intérêt des graines de la 0.107.

Simplement, pour un outil dont le but devient de plus en plus

> **« d’aider les joueurs à trouver des graines extrêmement particulières, avec des exigences très précises »**,

l’espace de graines plus vaste des nouvelles versions est à lui seul un élément très important.
