import os
shows={
 'The Lighthouse Keepers':(2023,'Drama','A family keeps the last lighthouse on a storm-battered coast, and the storms keep secrets of their own.',
   ['The Long Night','Signal Fire','The Wreck of the Marigold','Fog Season','Keeper\'s Log','High Water']),
 'Orbit Kitchen':(2024,'Comedy','Two chefs run the only restaurant on a space station, where nothing stays on the plate.',
   ['Zero-G Soufflé','The Critic Docks','Moon Cheese','Power Cut','The Captain\'s Table','Leftovers']),
 'Paper Moons':(2022,'Animation','An animated tale of a girl who folds paper into living things, and the paper city that follows her home.',
   ['The First Fold','Crane Weather','A Boat of Newspaper','The Origami Thief','Ink Rain','Unfolding']),
}
for name,(year,genre,plot,eps) in shows.items():
    d=f'shows/{name}'; os.makedirs(f'{d}/Season 01', exist_ok=True)
    open(f'{d}/tvshow.nfo','w').write(f'<?xml version="1.0" encoding="utf-8"?>\n<tvshow><title>{name}</title><plot>{plot}</plot><year>{year}</year><premiered>{year}-03-01</premiered><genre>{genre}</genre><mpaa>TV-PG</mpaa><studio>Stingray Demo</studio></tvshow>\n')
    for i,t in enumerate(eps,1):
        base=f'{d}/Season 01/{name} - S01E{i:02d} - {t}'
        open(base+'.nfo','w').write(f'<?xml version="1.0" encoding="utf-8"?>\n<episodedetails><title>{t}</title><season>1</season><episode>{i}</episode><aired>{year}-03-{i:02d}</aired><plot>Episode {i} of {name}: {t.lower()}. Made-up demo content for Stingray.</plot></episodedetails>\n')
        open(base+'.txt','w').write(t)  # title for the video maker
print('nfo ok')
