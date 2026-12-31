# Apparition des événements, de la file à la rencontre réelle

Prédire pour une graine la file des événements de chaque acte coûte relativement peu de calcul et donne une information très utile. Mais si vous demandez « Est-ce que le premier point d’interrogation peut me donner tel événement ? », le calcul et les vérifications changent. Le point d’interrogation doit d’abord devenir une salle d’événement. Ensuite, dans la file, le jeu saute les événements dont les conditions ne sont pas remplies à cet instant et ceux que vous avez déjà visités. La n-ième entrée de la file ne correspond donc pas forcément à l’événement rencontré au n-ième point d’interrogation.

L’itinéraire joue aussi. Certains chemins n’ont aucun point d’interrogation, d’autres en ont très peu. La présence d’un événement dans la file ne garantit pas de le rencontrer par n’importe quel chemin. Quand son apparition dépend de votre parcours, il faut aussi connaître votre or, vos PV, votre deck et les autres conditions à l’arrivée, ainsi que les événements déjà visités. Intégrer tout cela à une recherche à grande vitesse alourdirait considérablement le calcul.

Pour l’identité des événements, j’ai donc choisi que le filtre vous renseigne sur la file. Il retrouve l’ordre des candidats selon votre configuration, tient compte de la position liée au départ choisi et écarte les entrées dont on sait d’emblée qu’elles sont inadmissibles. À vous encore de juger des conditions qui dépendent de votre état futur. Je pense que cela suffit déjà à repérer de belles occasions. Pour savoir si la rencontre aura vraiment lieu, il faut aussi regarder la carte et le déroulement de la partie. Chaque acte a sa propre file. Même lorsque certains candidats sont communs à plusieurs actes, les files restent distinctes.

## Filtrer d’abord le type de salle des points d’interrogation

Parfois, vous n’avez pas besoin de garantir un événement précis. Vous voulez simplement éviter que les premiers points d’interrogation se transforment en combats ou en coffres. La page des événements permet donc de demander que **le 1er point d’interrogation, les 2 premiers ou les 3 premiers de l’acte I donnent tous une salle d’événement**.

Le calcul suit l’ordre d’entrée dans les points d’interrogation et ignore les restrictions de salle dues aux boutiques voisines. {{relic:JUZU_BRACELET}} ne compte comme acquis que si vous avez explicitement demandé de le prendre au départ. En multijoueur, il suffit qu’un joueur le demande, quelle que soit sa place. Le calcul ne simule ni acquisition ni perte en chemin.

Au changement d’acte, les probabilités des types de salle repartent de leurs valeurs initiales. Le flux aléatoire des points d’interrogation, lui, reprend là où l’acte précédent l’a laissé. Les salles des actes II et III dépendent donc du nombre de points d’interrogation déjà traversés. C’est pourquoi j’ai réservé ce filtre à l’acte I. Une fois la graine trouvée, vous pouvez choisir sur la [[map|carte]] les chemins des actes précédents pour voir la suite.

Ce critère répond à la question « En quel type de salle le point d’interrogation se transforme-t-il d’abord ? » Pour savoir s’il y a assez de points d’interrogation sur la carte et si vous pourrez y rencontrer l’événement voulu, il faut encore examiner le chemin et les conditions d’apparition.

Pour les filtres, voir [[events|Événements]]. Pour utiliser la carte dans les informations de la graine, voir [[map|Carte]].
