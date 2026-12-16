# Plan projektu GTAnimator

Postęp widać w [kamieniach milowych](https://github.com/funes781/GTAnimator/milestones) i w [zadaniach](https://github.com/funes781/GTAnimator/issues). Kolejność punktów to priorytety; 8 i 9 są opcjonalne.

## [1. UI/UX](https://github.com/funes781/GTAnimator/milestone/1)

Dokończyć interfejs, tak żeby dało się wygodnie animować.

- Cofanie i ponawianie zmian (Ctrl+Z / Ctrl+Y) (#1)
- Obracanie i przesuwanie kości myszką w widoku 3D (#2)
- Edycja kluczy na osi czasu (#3)
- Porządek w interfejsie (#4)

## [2. Propy, animacje i pedy](https://github.com/funes781/GTAnimator/milestone/2)

Propy w scenie, porządne wczytywanie i eksport animacji, lepsze pedy.

- Scena z wieloma obiektami (pedy i propy naraz) (#5)
- Format projektu: zapis i odczyt (#6)
- Eksport do .ycd.xml (#7)
- Eksport do binarnego .ycd (gotowy dla FiveM) (#8)
- Lepsze wczytywanie animacji (#9)
- Ładowanie propów z gry i z plików (.ydr / .yft / .xml) (#10)
- Tekstury na modelach (.ytd) (#11)
- Lepsze ładowanie pedów (#12)
- Testy automatyczne czytników i eksportu (#13)

## [3. MCP i agenci AI](https://github.com/funes781/GTAnimator/milestone/3)

AI ma sprawnie tworzyć zsynchronizowane animacje z propami i 2–3 pedami.

- Silnik sterowany komendami, bez okna (#14)
- Serwer MCP (#15)
- Narzędzia pomagające AI animować (#16)
- Sceny zsynchronizowane (2–3 pedów + propy) (#17)

## [4. Generowanie kodu](https://github.com/funes781/GTAnimator/milestone/4)

Gotowy kod animacja + ped + prop na życzenie gracza.

- Eksport zasobu FiveM (#18)
- Szablony kodu i podgląd przed zapisem (#19)

## [5. Linux, Windows, macOS](https://github.com/funes781/GTAnimator/milestone/5)

Program działa na wszystkich trzech systemach (później).

- Usunąć zależności tylko od Windows (#20)
- Paczki do pobrania i automatyczne buildy (#21)
- Testy na Linuksie i macOS (#22)

## [6. Customizacja i wygoda](https://github.com/funes781/GTAnimator/milestone/6)

Więcej ustawień i ułatwień.

- Własne skróty klawiszowe (#23)
- Ustawienia wyglądu (#24)
- Ułatwienia w pracy (#25)

## [7. RDR2 i inne gry](https://github.com/funes781/GTAnimator/milestone/7)

Obsługa kolejnych gier.

- Rozdzielić kod zależny od gry (#26)
- RDR2: odczyt archiwów, animacji i pedów (#27)
- Inne gry (#28)

## [8. Import z Unity i motion capture (opcjonalne)](https://github.com/funes781/GTAnimator/milestone/8)

Przenoszenie ruchu z zewnątrz na szkielet GTA.

- Retargeting na szkielet GTA (#29)
- Import FBX i BVH (#30)
- Import animacji z Unity (#31)

## [9. Kostiumy motion capture na żywo (opcjonalne)](https://github.com/funes781/GTAnimator/milestone/9)

Ruch z kostiumu widoczny od razu na pedzie.

- Rozpoznanie sprzętu i protokołów (#32)
- Podgląd na żywo i nagrywanie (#33)

## Zależności

- Scena z wieloma obiektami jest podstawą dla propów, scen z kilkoma pedami i MCP.
- MCP i generowanie kodu potrzebują najpierw eksportu animacji.
- Kostiumy motion capture potrzebują retargetingu.
