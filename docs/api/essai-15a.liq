# Prototypes de l'essai 15a (docs/api/plugin-azuracast.md). Pas du code livré : ni relu pour la production, ni chargé par le plugin.

# Essai 15a : plusieurs voix superposées, motif "titre voix titre voix titre..." (voix aux rangs impairs).
def essai_multi(voice_lead, next_lead, duck, requests, sounds) =
  lengths = list.map(portail_voice_played, requests)
  starts = ref([])
  t = ref(0.)
  list.iteri(fun (k, len) -> begin
    start =
      if k == 0 then 0.
      elsif (k mod 2) == 1 then t() - voice_lead
      else
        previous_music_end = list.nth(default=0., starts(), k-2) + list.nth(default=0., lengths, k-2)
        max(previous_music_end, t() - next_lead)
      end
    starts := list.append(starts(), [start])
    t := start + len
  end, lengths)
  def delayed(k) =
    offset = list.nth(default=0., starts(), k)
    s = azuracast.apply_amplify(list.nth(sounds, k))
    sequence(if offset > 0. then [(blank(duration=offset) : source), (s : source)] else [(s : source)] end)
  end
  n = list.length(sounds)
  indexes = list.init(n, fun (k) -> k)
  music = add(normalize=false, list.map(delayed, list.filter(fun (k) -> (k mod 2) == 0, indexes)))
  speech = add(normalize=false, list.map(delayed, list.filter(fun (k) -> (k mod 2) == 1, indexes)))
  origin = ref(-1.)
  source.methods(list.hd(sounds)).on_track(synchronous=true, fun (_) -> origin := source.time(music))
  def gain() =
    now = if origin() < 0. then 0. else source.time(music) - origin() end
    away = list.fold(fun (best, k) -> begin
      if (k mod 2) == 1 then
        a = list.nth(default=0., starts(), k)
        b = a + list.nth(default=0., lengths, k)
        min(best, max(max(a - now, now - b), 0.))
      else best end
    end, 1000., indexes)
    away >= 0.5 ? 1. : pow(10., duck * (1. - away / 0.5) / 20.)
  end
  mixed = insert_metadata(add(normalize=false, [amplify(override=null, gain, music), speech]))
  list.iteri(fun (k, s) -> begin
    if k > 0 then
      source.methods(s).on_metadata(synchronous=true, fun (m) -> mixed.insert_metadata(m))
    end
  end, sounds)
  (mixed : source)
end

def essai_multi_command(argument) =
  parts = string.split(separator=" ", argument)
  portail_voice_arm(
    build=fun (requests, sounds) -> essai_multi(3., 2., -12., requests, sounds),
    float_of_string(list.nth(default="", parts, 0), default=0.),
    float_of_string(list.nth(default="", parts, 1), default=0.),
    float_of_string(list.nth(default="", parts, 2), default=0.) / 1000.,
    list.map(fun (uri) -> string.base64.decode(uri), list.tl(list.tl(list.tl(parts))))
  )
end
portail_voice.register_command(description="Essai 15a", "multi", essai_multi_command)

# Essai 15a, méthode C : la source dédiée lit une liste, son par son, et patiente pendant une heure stricte.
essai_list = ref([])
def essai_next() =
  if list.is_empty(essai_list()) then
    null
  else
    uri = list.hd(essai_list())
    essai_list := list.tl(essai_list())
    null(request.create(uri))
  end
end
essai_show = request.dynamic(id="essai_show", prefetch=1, essai_next)

def essai_c(argument) =
  parts = string.split(separator=" ", argument)
  generation = portail_voice_generation()
  essai_list := list.map(fun (uri) -> string.base64.decode(uri), list.tl(list.tl(list.tl(parts))))
  def eligible() =
    generation == portail_voice_generation()
    and not portail_voice_live()
    and not azuracast.live_enabled()
    and not interrupting_queue.is_ready()
  end
  gate = switch(id="essai_gate", track_sensitive=false, [(eligible, (essai_show : source))])
  portail_voice_current := portail_voice.prepare(gate)
  "accepted"
end
portail_voice.register_command(description="Essai 15a C", "essai_c", essai_c)
