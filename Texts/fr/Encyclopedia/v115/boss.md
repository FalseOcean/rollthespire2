# Boss et variantes des actes

> Mécaniques de référence de Slay the Spire 2 Beta 0.115.0

RT2 peut filtrer la variante du premier acte, les boss de chaque acte et le duo de boss du dernier acte en A10, dans l’ordre. Le jeu les détermine dès le départ. Inutile d’atteindre la salle du boss pour les connaître.

## Variantes et historique des découvertes

| Acte | Variante |
| --- | --- |
| Acte I | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| Acte II | {{act:HIVE}} |
| Acte III | {{act:GLORY}} |

En 0.115.0, seul l’acte I a une variante aléatoire. Chaque variante a ses propres ennemis, événements, boss et autres éléments du monde.

Le jeu commence par réunir les variantes débloquées de l’acte I. Si tout est débloqué et que vous avez déjà découvert les deux, {{act:OVERGROWTH}} et {{act:UNDERDOCKS}} ont chacune 1/2 de chances de sortir.

En solo, une variante autre que celle par défaut a priorité si vous l’avez débloquée sans l’avoir encore découverte. Juste après avoir débloqué {{act:UNDERDOCKS}}, vous pourriez donc y entrer d’office. Une fois cette variante enregistrée comme découverte, le tirage normal reprend. Si vous avez fixé l’acte I dans les paramètres de départ, le jeu respecte ce choix.

## Les boss de chaque variante

### {{act:OVERGROWTH}}

- {{encounter:VANTOM_BOSS}}
- {{encounter:CEREMONIAL_BEAST_BOSS}}
- {{encounter:THE_KIN_BOSS}}

### {{act:UNDERDOCKS}}

- {{encounter:WATERFALL_GIANT_BOSS}}
- {{encounter:SOUL_FYSH_BOSS}}
- {{encounter:LAGAVULIN_MATRIARCH_BOSS}}

### {{act:HIVE}}

- {{encounter:THE_INSATIABLE_BOSS}}
- {{encounter:KNOWLEDGE_DEMON_BOSS}}
- {{encounter:KAISER_CRAB_BOSS}}

### {{act:GLORY}}

- {{encounter:QUEEN_BOSS}}
- {{encounter:TEST_SUBJECT_BOSS}}
- {{encounter:AEONGLASS_BOSS}}

En temps normal, le jeu choisit l’un des trois boss de l’acte, à raison de 1/3 chacun. {{encounter:WATERFALL_GIANT_BOSS}} appartient à {{act:UNDERDOCKS}} et ne peut donc pas accompagner {{act:OVERGROWTH}}.

Le tirage des boss partage avec les événements, les rencontres ordinaires, les élites et d’autres éléments le même générateur du monde, qui continue d’avancer. Quand la variante change, les listes de candidats et les étapes de génération précédentes changent aussi. RT2 détermine d’abord la variante réelle, puis reproduit la génération de son monde pour retrouver l’identité du boss.

## Les deux boss d’A10

Au dernier acte en A10, le jeu choisit le premier boss comme d’habitude, puis le second parmi les deux restants. Vous ne combattrez pas deux fois le même.

Par exemple, dans {{act:GLORY}}, la probabilité de base d’obtenir {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} est de **1/3 × 1/2 = 1/6**. L’ordre compte. RT2 permet de préciser séparément le premier et le second boss ainsi que de combiner ces critères avec la variante de l’acte.

## À quel combat tombe le premier groupe fort ?

Dans l’analyse de graine, vous pouvez consulter séparément l’ordre des combats ordinaires et celui des élites. Les combats ordinaires commencent par une série de groupes faibles. Le premier groupe fort occupe la quatrième place dans {{act:UNDERDOCKS}}, mais la troisième dans {{act:HIVE}}. Un combat ordinaire révélé par un point d’interrogation vous fait aussi avancer d’une place. Si vous passez votre temps à éviter les ennemis, vous pourriez ne jamais voir certains des derniers groupes de tout l’acte.
