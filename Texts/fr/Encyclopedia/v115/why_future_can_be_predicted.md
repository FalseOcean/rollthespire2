# Pourquoi peut-on prédire l’avenir ?

Vous n’avez rien acheté au faux Marchand. Pourquoi les articles de la boutique suivante peuvent-ils tout de même changer ? Le faux Marchand choisit ses articles avec le générateur propre à l’événement, mais fixe leurs prix avec `Shops`. Quand vous voyez les prix, le flux aléatoire dont se servira la prochaine boutique ordinaire a déjà avancé.

Dans la Tour, la graine fixe le point de départ de nombreux tirages aléatoires. Pour calculer ce qu’une action donnera, il faut savoir dans quel flux elle puise, jusqu’où il a avancé et parmi quels candidats elle fait son choix. Filtrer des graines, c’est passer d’une graine à l’autre et calculer la partie du processus qui vous intéresse pour voir si elle donne ce que vous souhaitez. Pour savoir comment le texte de la graine devient un point de départ, poursuivez avec [[seed-history|Les graines, que cherchons-nous au juste ?]].

Dans une boutique ordinaire, générer les cartes et tirer la rareté des reliques ordinaires fait avancer le flux des boutiques. Les récompenses de combat, elles, utilisent `Rewards`. Quand vous voyez les récompenses, les nombres aléatoires ont déjà servi. Même si vous passez votre tour, les récompenses suivantes reprendront le flux à la position qu’il a atteinte.

Si vous transformez une carte avec Nouvelle page et ouvrez ensuite la Boîte de Pandore, la boîte reprend votre propre flux `Transformations`. Si vous transformez des cartes au Bosquet des Morphiques, c’est le flux de l’événement qui sert. Même si deux ouvertures de la Boîte de Pandore partent de la même position aléatoire, le nombre de Frappes et de Défenses de base retirables qui restent dans le deck détermine aussi combien de cartes la boîte peut transformer.

## Combien de nombres aléatoires un mélange consomme-t-il ?

Un effet comme celui de la Peinture de guerre, qui mélange les candidats, tire un nombre dans le flux d’origine et s’en sert pour initialiser un flux temporaire qui effectue tout le mélange. Ajouter un candidat peut changer le résultat du mélange. Le flux d’origine n’aura tout de même avancé que d’un pas. Pour tirer leur malédiction finale, les Osselets reprennent justement le même flux personnel que la Peinture de guerre. Pour savoir comment remplir les critères de capsule en filtrant la malédiction, voir [[neow-bones-curse|La malédiction finale des Osselets]].

Pour aller plus loin, certaines questions demandent aussi de savoir quel chemin vous prendrez, combien de combats vous livrerez et ce que vous choisirez lors des événements. Une fois qu’on sait simuler un résultat en fonction de ces choix, il reste à voir si la recherche de graines permet d’exprimer directement le critère que vous avez en tête. Pour des exemples concrets, voir [[events|Événements]] et [[event-transform-results|Transformations des événements]].
