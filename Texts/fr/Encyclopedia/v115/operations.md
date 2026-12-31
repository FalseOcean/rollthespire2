# Prédiction des actions

Au départ, je n’avais pas prévu de faire des prédictions en partie. Puis, à force de jouer, je me suis mis à vouloir voir de plus en plus de choses. J’avais aussi envie de relier recherche de graines, analyse et actions en partie dans un seul mod. Alors je m’y suis mis.

Personnellement, j’active le mode complet. Pour le mode équitable, je me suis inspiré de Random Foreseer en essayant de m’en tenir aux actions qu’on peut retenter en sauvegardant et en rechargeant.

Le solo et le multijoueur se règlent séparément. Les réglages d’avant la mise à jour sont conservés pour le solo. En multijoueur, la prédiction est désactivée par défaut.

- **Désactivé** masque les aperçus des résultats d’actions.
- **Équitable** ne montre que les actions qu’on peut retenter dans la salle actuelle après rechargement. En multijoueur, on se demande si l’hôte peut recharger et l’équipe recommencer. Par exemple, on peut rejouer une dispute de coffre avec les mêmes votes. Les prévisions de la salle suivante, des potions après combat et autres prédictions de ce type sont masquées.
- **Complet** affiche les aperçus pris en charge. Si vous utilisez aussi Random Foreseer, l’élimination automatique des doublons tient compte des fonctions activées dans l’autre mod.

## Pour quelles actions verra-t-on un résultat ?

La prédiction des actions lit la situation actuelle. Si vous enchaînez plusieurs actions, le choix précédent a déjà modifié le point de départ du suivant. Regardez de nouveau la prédiction dans le nouvel état. Ce que l’on peut confirmer s’affiche d’abord. Pour la suite, tout dépend des effets que le modèle sait traiter.

Je privilégie les prédictions qui aident à choisir et dont les résultats sont relativement stables. Quand un résultat est très sensible aux perturbations et qu’il change rarement la décision, je me demande si le prédire vaut tout cet effort. Voir aussi [[top-bar|Prédictions de la barre supérieure]] et [[mods|Mods]].
