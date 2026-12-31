# Sphère de cristal, guidage sur le plateau et choix des récompenses en partie

Depuis la version 1.3.3, RT2 propose des prédictions en partie pour la Sphère de cristal. L’assistant lit **l’état de la Sphère de cristal du joueur local**. En solo comme en multijoueur, il cherche quelles récompenses vous pouvez obtenir ensemble et vous guide pour révéler les cases et prendre les récompenses à la main. Il ne planifie ni tout votre itinéraire à venir ni les actions de vos coéquipiers.

## Lire le plateau et choisir le nombre de tentatives

Dans les paramètres, activez l’affichage de l’accès aux outils en partie. Une fois dans la Sphère de cristal, cliquez sur les osselets en haut à droite de l’écran. Avant de commencer le plateau, vous pouvez comparer les **3 tentatives payantes** aux **6 tentatives avec Dette**. Une fois la partie commencée, le calcul reprend avec le plateau actuel et les **tentatives restantes**.

Avant de payer, cliquez sur **Comparer les entrées**. L’assistant vérifiera séparément si chaque option permet d’obtenir tous les objectifs du même ensemble. La comparaison s’actualise quand vous ajoutez ou retirez des objectifs. Sans objectif, elle ne porte que sur l’or. Tant que le calcul est en cours ou en pause, une solution peut encore apparaître. Changer d’aperçu conserve vos objectifs. Seule une solution vérifiée permet de lancer le guidage. Choisissez vous-même votre entrée dans l’événement du jeu.

L’**or du plateau** est la somme brute révélée en suivant cette solution. L’**or à récupérer** tient compte de vos reliques actuelles, pile par pile. Le **solde net** ne comprend que la variation d’or à l’entrée et l’or à récupérer. Il laisse de côté les changements ultérieurs dus aux cartes prises, aux nouvelles reliques ou à l’effet de Dette. Le plafond d’or correspond à la somme maximale sur le plateau en respectant vos objectifs.

« Éviter les malédictions de la grille » s’applique aux malédictions révélées en retournant les cases. Cette option ne vous dispense pas de la malédiction reçue à l’entrée avec la formule à crédit.

## Choisir les récompenses qu’on peut obtenir ensemble

Cliquez sur une récompense déjà trouvée pour l’ajouter aux objectifs, sans attendre la fin de tous les calculs. Les options suivantes sont revérifiées en fonction de vos objectifs actuels. Une récompense accessible isolément peut être incompatible avec les autres. Les versions normales et améliorées des cartes sont affichées et vérifiées séparément. Regardez bien quelle version vous sélectionnez.

Pour les cartes, l’assistant examine les récompenses initiales générées d’après votre état à son ouverture. Il tient compte des reliques de type œuf déjà en votre possession, des améliorations naturelles et des enchantements activés. Les reliques {{relic:WHETSTONE}}, {{relic:WAR_PAINT}} ou les œufs obtenus cette fois-ci ne créent pas de nouvelles cibles améliorées. Leurs effets réels s’appliquent tout de même. Une amélioration ultérieure n’invalide pas à elle seule une cible qui correspondait à la récompense initiale.

L’option « Enchantements précis » est désactivée par défaut. La recherche porte alors sur le nom et l’état d’amélioration de la carte, quel que soit son enchantement. Une fois l’option activée, elle distingue les cartes **sans enchantement** de celles qui portent **un enchantement précis avec une valeur donnée**. Ce réglage est indépendant du nouveau tirage du Bois flotté. Le modifier efface les objectifs et relance le calcul.

Vous pouvez mettre le calcul en pause et le reprendre. La pause conserve les résultats obtenus sans en garantir l’exhaustivité. **« Pas encore trouvé » et « Exclu » sont deux états différents.** Une cible encore absente ou une combinaison en cours de vérification peut rester accessible. « Tous les candidats répondant aux conditions actuelles ont été examinés » concerne les récompenses compatibles. Cela ne signifie pas que toutes les façons de révéler les cases ont été énumérées.

Vous pouvez cliquer sur une récompense grisée pour l’étudier à part. Si vous changez de cible, l’assistant réutilise les calculs encore valables. Tant que l’état du même événement reste inchangé, vous pouvez aussi fermer et rouvrir le panneau sans perdre vos choix ni les solutions déjà trouvées.

Sans récompense sélectionnée, l’assistant cherche par défaut comment obtenir le plus d’or possible. Vous pouvez aussi lancer directement le guidage sur le plateau. Si vous choisissez des récompenses, l’optimisation de l’or les conserve. La solution affiche séparément la somme actuelle et l’état de l’optimisation. La mention « Or maximal du plateau » n’apparaît qu’une fois une borne supérieure fiable atteinte ou la recherche exhaustive terminée. En pause, la meilleure solution trouvée reste disponible. Même si toutes les récompenses possibles sont connues, l’optimisation de l’or peut se poursuivre.

## Suivre la solution à la main

Après avoir fixé vos objectifs et lancé le guidage, vous devez encore choisir dans le jeu le nombre de tentatives correspondant, changer d’outil à la main, cliquer sur les cases indiquées et les révéler dans l’ordre conseillé. L’assistant montre simplement l’étape suivante et marque les cases. Il ne clique sur rien et ne prend aucune récompense à votre place.

Si vous possédez {{relic:DRIFTWOOD}}, l’option « Relances du Bois flotté » est activée par défaut. Vous pouvez la désactiver. Après avoir révélé les cases, faites un nouveau tirage pour les lots indiqués. Une fois chaque lot traité, cliquez sur « Passer » pour revenir à la liste des récompenses. Quand tous les nouveaux tirages sont terminés, prenez les récompenses prévues. Tous les lots n’ont pas besoin d’un nouveau tirage. L’assistant ne planifie pas non plus de prendre d’abord une relique pour exploiter son effet et changer les cartes visées.

Si vous possédez {{relic:PAELS_WING}}, l’assistant tient compte du compteur de sacrifices actuel pour chercher les reliques que vous pouvez obtenir par sacrifice en plus des cartes choisies. Ces reliques portent l’icône de l’Aile de Paël en haut à gauche. Chaque sacrifice consomme un lot entier de cartes et deux sacrifices donnent une relique. Impossible de prendre une carte d’un lot et de le sacrifier aussi. Suivez l’ordre des prises et des sacrifices indiqué sans prendre d’autres récompenses à l’avance. Pour l’instant, l’assistant ne traite pas ensemble le Bois flotté et l’Aile de Paël. Il respecte aussi la limite du jeu sur le nombre de boutons permettant de remplacer une récompense.

En passant normalement de l’aperçu au plateau de 3 ou 6 tentatives choisi, vous conservez votre solution. Prendre une relique ordinaire n’interrompt pas non plus le guidage du seul fait que l’inventaire change. En revanche, si les cartes, les améliorations, l’état du générateur de l’événement ou vos actions s’écartent de la solution, l’ancien guidage s’arrête.

**Vous avez cliqué sur la mauvaise case et il vous reste des tentatives de divination ?** Rouvrez l’assistant. Après avoir vérifié qu’il s’agit bien de votre plateau et de la même partie, il conserve vos objectifs et recalcule avec les tentatives restantes. Si vous ne pouvez plus tout obtenir, cliquez sur le × à côté d’un objectif pour le retirer et refaire le calcul. Une fois la nouvelle solution vérifiée, relancez le guidage.

## Affichage et limites

L’étape en cours s’affiche au lancement du guidage. **Le masque translucide est une option indépendante, désactivée par défaut.** L’activer ne lance pas automatiquement le guidage. Vos préférences pour « Éviter les malédictions de la grille », « Relances du Bois flotté », « Enchantements précis » et « Masque translucide » sont enregistrées et réutilisées lors des événements suivants.

En mode ordinaire, la prédiction repose sur l’état du joueur local au moment de la lecture. Si vous choisissez un enchantement exact qui dépend d’un générateur partagé, tout changement de l’état concerné invalide l’ancien guidage et impose une nouvelle lecture. En multijoueur, surveillez en particulier les actions de vos coéquipiers. Pour le contenu de mods inconnus, l’assistant tente le calcul à partir des propriétés ordinaires. Les effets spéciaux peuvent causer des écarts. N’hésitez pas à signaler un problème de calcul ou d’interface. Pour les questions courantes sur les résultats, voir [[faq|FAQ]]. Pour le contexte de jeu, voir [[default-environment]].
