# Chemins sur la carte, un seul ou tous ?

« Donnez-moi un chemin avec 5 élites » et « Quel que soit mon chemin, je veux passer par 1 feu et 3 élites au maximum » sont deux demandes différentes. Pour la première, il suffit de trouver un chemin. Pour la seconde, il faut tous les vérifier. On compte ici les chemins complets du départ au boss. Les 5 élites peuvent être réparties tout au long du trajet.

## Minimum, maximum et sens de la comparaison

Le **nombre garanti (Guaranteed)** est le minimum sur l’ensemble des chemins complets. Le **maximum accessible (Reachable Max)** est le maximum sur ces mêmes chemins. C’est en ajoutant « au moins » ou « au plus » qu’on précise si la condition doit valoir pour un chemin ou pour tous.

| Condition | Signification réelle |
| --- | --- |
| `Nombre garanti ≥ K` | Tous les chemins passent par au moins K nœuds du type demandé |
| `Nombre garanti ≤ K` | Il existe un chemin passant par au plus K nœuds du type demandé |
| `Maximum accessible ≥ K` | Il existe un chemin passant par au moins K nœuds du type demandé |
| `Maximum accessible ≤ K` | Tous les chemins passent par au plus K nœuds du type demandé |

Pour le chemin à 5 élites, demandez « Maximum accessible d’élites d’au moins 5 ». Pour imposer au plus 1 feu et 3 élites quel que soit le chemin, plafonnez les deux maximums accessibles respectivement à 1 et à 3.

En mode courant, vous pouvez fixer pour chaque acte un objectif de nombre sur le chemin, avec un minimum d’élites, de feux ou de points d’interrogation. « Total des trois actes » additionne les maximums accessibles du même type de nœud sur les trois actes de la même graine. Vous pouvez le combiner avec les objectifs par acte.

## Réunir plusieurs types de salles sur un même chemin

Une carte peut avoir un chemin avec 5 élites et un autre avec 4 feux. Même si les deux maximums accessibles conviennent, il reste à savoir si l’on peut réunir ces salles sur un seul trajet. Pour l’exiger, choisissez un acte et ouvrez « Tracé avancé ». Le trajet découpé en groupes devient l’objectif de cet acte. Vous pouvez toujours filtrer en même temps les propriétés de la carte.

Par exemple, je veux visiter une boutique et combattre deux élites avant de rejoindre un feu. L’ordre entre la boutique et les élites m’importe peu. Faites glisser une boutique et deux nœuds d’élite, encadrez-les pour former un groupe, puis placez le feu à part derrière. Il faut avoir visité les trois salles du premier groupe avant qu’un feu puisse compter pour le second. Des combats ordinaires, des points d’interrogation et d’autres salles peuvent s’intercaler. Les deux élites doivent occuper deux nœuds distincts. Le combat ordinaire imposé au départ et le feu fixe avant le boss ne comptent pas pour les nœuds tracés à la main. Les coffres n’interviennent pas dans l’ordre. Une fois la graine trouvée, vous pouvez consulter dans le résultat le chemin qui remplit ces conditions.

## Combats ordinaires obligatoires au départ

Cette propriété compte les combats ordinaires consécutifs qu’on ne peut pas éviter au début. Une valeur de 6 signifie que, quelle que soit la branche choisie au départ, on doit d’abord traverser six salles de combat ordinaire. La série s’arrête dès que le chemin présente un autre type de salle.
