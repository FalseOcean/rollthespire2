# Que trouverez-vous dans chaque boutique ?

Le filtre des boutiques permet de préciser des reliques, des cartes incolores et des potions. Les deux cartes incolores sont toujours une inhabituelle et une rare. La relique exclusive aux boutiques vient de son propre sac. Les cartes de personnage utilisent aussi `Shops`, mais les récompenses de cartes générées lors des combats précédents modifient le correctif de rareté, ce qui peut changer les cartes en vente. C’est pourquoi je n’ai pas encore proposé de filtre pour viser une carte de personnage précise.

## On compte les boutiques dans l’ordre des visites

Le numéro suit **l’ordre dans lequel vous entrez réellement dans les boutiques ordinaires**. Passer devant une boutique sans y entrer ne compte pas. Si vous trouvez ce que vous cherchez dans la deuxième boutique, il faut encore que la carte offre un chemin passant par deux boutiques. En multijoueur, chaque joueur a son propre état de stock.

- Pour les reliques ordinaires, on regarde les emplacements de gauche et du milieu des 1 à 3 premières boutiques. Toutes les cibles doivent apparaître. Elles peuvent se répartir sur plusieurs boutiques, sans contrainte de position à gauche ou au milieu.
- Pour la relique exclusive du troisième emplacement et les deux cartes incolores, vous pouvez préciser séparément le numéro de la boutique ou simplement exiger leur présence dans une plage. Chaque critère se règle indépendamment, jusqu’aux cinq premières boutiques.
- Les potions se filtrent par joueur et par numéro de boutique, à raison de trois fioles par boutique.

L’analyse de graine affiche le stock initial de cinq boutiques à partir de la première. En partie, l’aperçu commence à la prochaine boutique dont le stock n’a pas encore été généré. Le sous-total additionne les prix affichés avant réduction. Le filtre confirme la mise en vente. Pour savoir si vous pourrez acheter l’article, il faudra voir combien d’or vous avez en entrant.

Chaque boutique reprend l’état de Shops laissé par la précédente **après la génération de tout son stock**. Les prix du faux Marchand et le réapprovisionnement du Coursier peuvent faire avancer ce flux de quelques pas supplémentaires. Voir [[shop-stability]]. Pour les prélèvements de reliques dans les sacs, voir [[relic-shop-consumption]].
