# NotchHider

<img src="logo.png" width="96" alt="Logo NotchHider">

Petit programme Windows qui cache la barre des tâches et l'île de NotchPixel jusqu'au passage de la souris.

- **Barre du bas** : elle apparaît quand la souris touche le bas de l'écran, séparément sur chaque écran.
- **Île du haut** : elle apparaît quand la souris touche le haut de l'écran, au milieu. Elle se cache même pendant un appel.
- **Alertes** : l'île sort toute seule pour une alerte courte, puis se recache.

Projet non officiel, sans lien avec l'éditeur de NotchPixel. Il ne modifie ni les fichiers ni les réglages de NotchPixel : il déplace seulement ses fenêtres.

## Utilisation

Il faut Windows 10 ou 11 (64 bits), et NotchPixel avec sa barre en bas et son île en haut au centre.

1. Télécharge `NotchHider.exe`.
2. Lance-le. Aucune fenêtre ne s'ouvre, c'est normal.

Pour l'arrêter et tout remettre en place :

```powershell
.\NotchHider.exe --stop
```

Il ne se lance pas tout seul au démarrage de Windows. Pour ça, mets un raccourci vers `NotchHider.exe` dans le dossier qui s'ouvre avec `Win + R`, puis `shell:startup`.

## Générer le .exe

Double-clique sur `build.bat`. Il utilise le compilateur C# fourni avec Windows, il n'y a rien à installer.

## Réglages

Ils sont en haut de `NotchHider.cs`. Relance `build.bat` après un changement.

| Réglage | Rôle | Valeur |
|---|---|---|
| `EdgePx` | Distance du bord qui fait apparaître la barre ou l'île | 2 px |
| `StayPx` | Zone du bas où la barre reste affichée | 64 px |
| `HideDelayMs` | Attente avant de se cacher | 400 ms |
| `SlideMs` | Durée de l'animation | 160 ms |
| `LookMs` | Fréquence de recherche d'une alerte | 250 ms |
| `LearnMs` | Au-delà, ce n'est plus une alerte : l'île se cache | 8000 ms |

## Limites

- Une mise à jour de NotchPixel peut casser le masquage. Testé avec la version 0.5.135.0.
- Au début d'un appel, l'île peut rester visible environ 8 secondes.
- Une alerte presque de la même taille que le minuteur d'appel peut passer inaperçue.
