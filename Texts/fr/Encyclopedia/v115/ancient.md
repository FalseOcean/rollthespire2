# Les Anciens et les conditions à déclarer

Quand on filtre les Anciens, deux questions viennent tout de suite à l’esprit. Qui vais-je rencontrer à cet acte ? Cet Ancien va-t-il me proposer la relique que je veux ? Or, beaucoup d’offres ont aussi des conditions d’apparition. Au moment de la rencontre, votre deck, vos reliques et les familiers obtenus lors d’événements déterminent quelles options peuvent entrer dans le tirage.

Les conséquences sont doubles. La première est assez évidente. Si vous ne remplissez pas les conditions d’une relique qui vous intéresse, l’Ancien ne vous la proposera pas. La seconde passe facilement inaperçue. Même si cette relique ne vous intéresse pas du tout, son absence du tirage peut changer les autres options que vous espériez obtenir.

## Imaginez un paquet de cartes

Pour vous représenter le choix de reliques de Tanx, imaginez qu’on mélange un paquet et qu’on en retourne les trois premières cartes. Dans le jeu de base en version 0.115.0, Tanx a neuf reliques d’office. Une dixième, {{relic-icon:TRI_BOOMERANG}}, ne s’y ajoute que si votre deck contient au moins trois cartes pouvant recevoir l’enchantement « Instinct ».

Si la carte que vous cherchez n’est pas dans le paquet, vous aurez beau le mélanger, elle ne sortira jamais. Voilà le premier effet. Pour le second, prenez la même graine et mélangez neuf cartes, puis dix. Le mélange lui-même ne se déroule plus de la même façon et les trois cartes du dessus peuvent changer. Même si vous ne cherchez qu’une des neuf reliques de base, il vaut donc la peine d’indiquer si le Tri-boomerang peut apparaître.

Cette comparaison illustre un principe. **Les conditions d’admission au tirage influent sur toute la génération.** Les Anciens ne mélangent pas tous leurs reliques dans un seul grand paquet. Certains en tirent une par emplacement fixe, d’autres attribuent des poids aux reliques ou font intervenir plusieurs branches. Les règles varient, mais le jeu commence toujours par établir les choix admissibles avant de produire les offres.

## Pourquoi demander au joueur de prévoir son état futur ?

Le problème, c’est qu’au moment de filtrer, RT2 ne peut pas déduire de la seule graine dans quel état vous arriverez réellement chez l’Ancien. Vous aurez peut-être retiré vos Frappes de base, transformé la carte de départ propre à votre personnage, perdu votre relique de départ ou adopté un familier lors d’un événement. Tout dépend de vos choix en chemin. Prendre le deck de départ à la place ne suffit pas.

Dans les parties les plus courantes, beaucoup d’options sont admissibles. Mais on se sert justement parfois du filtre pour trouver des combinaisons rares. Ce serait dommage de négliger ces changements de conditions sous prétexte qu’ils arrivent rarement. RT2 aurait alors calculé les bonnes offres pour une liste de reliques, et vous en trouveriez une autre à votre arrivée.

Je pourrais aussi chercher des graines qui proposent la relique visée que les conditions soient remplies ou non. Il faudrait alors examiner un grand nombre d’états et de combinaisons, ce qui coûterait cher pour une recherche à grande vitesse. J’ai donc choisi de vous laisser cette appréciation. **Vous déclarez l’état dans lequel vous pensez arriver chez l’Ancien et RT2 filtre les graines sous cette hypothèse.** Vous n’avez aucune obligation de vouloir la relique en question ni de l’éviter. La marquer indisponible l’exclut du tirage correspondant.

Pour limiter la saisie, RT2 considère par défaut que toutes les conditions qu’il vous permet de déclarer sont remplies. C’est une convention. Rien ne garantit que ce sera encore le cas au bout de votre itinéraire. Si vous savez qu’une condition cessera d’être remplie, ajustez-la selon votre état à l’arrivée. En multijoueur, examinez le cas de chaque joueur séparément.

## Les offres et les règles de chaque Ancien

Vous pouvez préciser l’identité de l’Ancien, les reliques qu’il doit proposer ou encore demander que plusieurs reliques figurent **ensemble dans une même offre**. Si un emplacement fixe ne peut donner qu’une relique, impossible d’y faire apparaître deux cibles à la fois. Chercher une relique dans l’offre et chercher un effet précis après l’avoir prise sont aussi deux demandes distinctes.

Pour Neow à l’acte I, voir [[neow]]. Voici le détail des règles des actes II et III.

- [[ancient-darv]] pour la répartition de Darv entre les actes, ses reliques ordinaires et la branche du Grimoire poussiéreux.
- [[ancient-pael]] pour les trois emplacements de Paël, le poids des reliques et les familiers issus d’événements.
- [[ancient-tezcatara]] pour les emplacements fixes de Tezcatara et la présence de Frappes de base.
- [[ancient-orobas]] pour les branches d’Orobas, la cible du Verre marin et la présence des objets de départ.
- [[ancient-act3]] pour les Anciens propres à l’acte III, dont l’exemple des neuf ou dix cartes de Tanx.
