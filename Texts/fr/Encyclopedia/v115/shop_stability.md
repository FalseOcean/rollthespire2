# Boutiques, quels résultats risquent de changer ?

En général, il est plus facile de prédire Shops au fil des visites que de suivre Rewards. Mais Shops sert aussi en dehors de la génération du stock initial des boutiques ordinaires. Quand je dis qu’on peut prédire de façon stable les cartes incolores, je suppose donc toujours qu’entre ces visites, rien d’autre ne fait avancer Shops.

## Le faux Marchand a déjà fixé ses prix avant de vendre quoi que ce soit

Le faux Marchand tire ses six fausses reliques dans la liste des contrefaçons avec le flux propre à l’événement. Il ne puise pas dans le sac des reliques de boutique du joueur. En revanche, à la génération des articles, la variation de prix de chacun utilise le flux Shops du joueur.

Après une rencontre avec le faux Marchand, même si vous n’achetez rien, la boutique ordinaire suivante peut donc lire ses nombres aléatoires à une autre position. Les cartes incolores prévues peuvent changer en conséquence. La vraie difficulté tient moins à la génération des six articles qu’à la certitude de rencontrer ou non le faux Marchand sur le chemin que vous prendrez réellement. Le filtre des boutiques ne reconstitue pas encore cet historique pour chaque graine.

## Le réapprovisionnement du Coursier fait lui aussi avancer Shops

{{relic-icon:THE_COURIER}} réapprovisionne l’emplacement d’un article après son achat. La réduction elle-même ne demande aucun nombre aléatoire, mais le jeu doit encore générer l’identité ou le prix du nouvel article. Même si vous achetez autre chose qu’une carte incolore, le réapprovisionnement fait avancer Shops et peut changer les cartes incolores des boutiques suivantes.

Il faut distinguer « réapprovisionner un emplacement de relique » et « remettre une relique exclusive aux boutiques ». Quand vous achetez la relique exclusive, son emplacement peut être rempli, mais la nouvelle relique fait l’objet d’un tirage entre commune, inhabituelle et rare. **Ce tirage ne peut plus donner la catégorie exclusive aux boutiques.** Même en multipliant les achats avec le Coursier, vous ne pourrez donc pas faire sortir les reliques exclusives suivantes dans la même boutique.

Le faux Marchand ne puise pas dans le sac des reliques de boutique et les réapprovisionnements du Coursier ne le font pas davantage. Malgré ces deux effets, la relique exclusive initiale de chaque boutique ordinaire garde donc sa correspondance avec le numéro de visite. Pour les autres mécaniques qui retirent directement des reliques ou modifient leurs conditions de vente, voir [[relic-shop-consumption]]. Pour le sac partagé distinct utilisé par les coffres, voir [[relic-chests]].

## Les hypothèses que j’ai retenues pour le filtre

Pour inclure à la fois le faux Marchand et les réapprovisionnements, il faudrait savoir si l’événement apparaît vraiment, si vous obtenez le Coursier, ce que vous achetez et combien de réapprovisionnements ont lieu. Ces demandes sont tout à fait légitimes, mais le filtre actuel des boutiques ne permet pas d’indiquer ces étapes du parcours.

La recherche actuelle de cartes incolores suppose donc que **le jeu génère dans l’ordre les stocks initiaux des boutiques ordinaires, sans autre tirage dans Shops entre les visites.** Dans ces conditions, les cartes incolores correspondent de façon stable au numéro de visite. Si l’une des situations décrites plus haut se produit en partie, il faut réévaluer les résultats suivants. Les reliques exclusives aux boutiques sont généralement encore plus stables. C’est justement pour ça que je les ai sorties de la suite générale des reliques pour les placer sur la page des boutiques. Pour accéder au filtre et comprendre les numéros, voir [[shop]].
