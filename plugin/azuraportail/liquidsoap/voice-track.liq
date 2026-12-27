# Portail: a dedicated source, before the live fallback and after the AutoDJ crossfade.
portail_voice_generation = ref(0)
portail_voice_live = ref(false)
portail_voice_live_until = ref(0.)
portail_voice_current = ref(null)
portail_voice_occupied_until = ref(0.)
portail_voice = source.dynamic(id="portail_voice", portail_voice_current)

# Cette source passe après la correction de volume de l'AutoDJ : même traitement ici, sinon un titre
# choisi sort plus bas que les autres quand AutoCue est actif.
def portail_voice_sequence(_, sounds) =
  (azuracast.apply_amplify((sequence(sounds) : source)) : source)
end

# Durée jouée d'un son préparé : entre son entrée et sa sortie, comme à l'antenne. 0 si inconnue.
def portail_voice_played(r) =
  m = request.metadata(r)
  full = float_of_string(list.assoc(default="", "duration", m), default=0.)
  cue_in = float_of_string(list.assoc(default="", "liq_cue_in", m), default=0.)
  cue_out = float_of_string(list.assoc(default="", "liq_cue_out", m), default=full)
  cue_out - cue_in
end

# Voix calée sur la fin du premier titre et le début du second (VT-05), avec le calage et la courbe de
# l'écoute (web/src/lib/voice-mix.ts) : baisse linéaire en décibels, 0,5 s avant et après la voix.
# Aucun fichier mixé : les trois sons sont mélangés au moment de jouer. Calage inapplicable : à la suite.
def portail_voice_overlap(voice_lead, next_lead, duck, requests, sounds) =
  lengths = list.map(portail_voice_played, requests)
  previous_length = list.nth(default=0., lengths, 0)
  voice_length = list.nth(default=0., lengths, 1)
  if previous_length <= 0. or voice_length <= 0. or voice_lead > previous_length then
    log.important(label="portail", "Superposition impossible : les trois sons à la suite.")
    portail_voice_sequence(requests, sounds)
  else
    previous = azuracast.apply_amplify(list.nth(sounds, 0))
    voice = azuracast.apply_amplify(list.nth(sounds, 1))
    next = azuracast.apply_amplify(list.nth(sounds, 2))
    voice_start = previous_length - voice_lead
    voice_end = voice_start + voice_length
    next_start = max(previous_length, voice_end - next_lead)
    # Chaque son attend son tour derrière son propre silence, puis tout est additionné. Une séquence des deux
    # titres ne convient pas : mélangée, elle écarte le premier s'il n'est pas prêt au premier instant.
    def delayed(offset, sound) =
      sequence(if offset > 0. then [(blank(duration=offset) : source), (sound : source)] else [(sound : source)] end)
    end
    music = add(normalize=false, [(previous : source), (delayed(next_start, next) : source)])
    speech = delayed(voice_start, voice)
    origin = ref(-1.)
    source.methods(list.hd(sounds)).on_track(synchronous=true, fun (_) -> origin := source.time(music))
    def gain() =
      t = if origin() < 0. then 0. else source.time(music) - origin() end
      away = max(max(voice_start - t, t - voice_end), 0.)
      away >= 0.5 ? 1. : pow(10., duck * (1. - away / 0.5) / 20.)
    end
    # Un mélange ne transmet que les métadonnées de la musique : celles de la voix sont réinsérées, sinon
    # elle n'aurait pas de ligne d'historique.
    mixed = insert_metadata(add(normalize=false, [amplify(override=null, gain, music), speech]))
    source.methods(list.nth(sounds, 1)).on_metadata(synchronous=true, fun (m) -> mixed.insert_metadata(m))
    (mixed : source)
  end
end

# Prépare tous les sons avant d'armer : s'il en manque un, rien ne part.
def portail_voice_arm(~build=portail_voice_sequence, due, deadline, length, uris) =
  generation = portail_voice_generation()
  if deadline <= time() or portail_voice_live() or azuracast.live_enabled() or portail_voice_live_until() >= due then
    "expired_or_live"
  elsif portail_voice_occupied_until() > time() then
    "busy"
  else
    requests = list.map(fun (uri) -> request.create(uri), uris)
    if not list.for_all(fun (r) -> request.resolve(r, timeout=settings.azuracast.request_timeout()), requests) then
      list.iter(request.destroy, requests)
      "unavailable"
    elsif generation != portail_voice_generation() or portail_voice_live() or azuracast.live_enabled() or deadline <= time() then
      list.iter(request.destroy, requests)
      "expired_or_live"
    else
      started = ref(false)
      interrupted = ref(false)
      sounds = list.map(fun (r) -> (request.once(r) : source), requests)
      # Le départ se lit sur le premier son : un mélange de sources ne transmet pas toujours ses marques.
      source.methods(list.hd(sounds)).on_track(synchronous=true, fun (_) -> begin
        portail_voice_occupied_until := time() + length
        started := true
      end)
      voice = build(requests, sounds)
      def eligible() =
        strict_ready = interrupting_queue.is_ready()
        if strict_ready and started() then
          interrupted := true
        end
        generation == portail_voice_generation()
        and not portail_voice_live()
        and not azuracast.live_enabled()
        and not strict_ready
        and not interrupted()
        and (started() or time() < deadline)
      end
      eligible_voice = switch(id="portail_voice_gate", track_sensitive=false, [(eligible, voice)])
      portail_voice_current := portail_voice.prepare(eligible_voice)
      portail_voice_occupied_until := deadline
      "accepted"
    end
  end
end

# <heure> <limite> <durée en ms> <son>
def portail_voice_add(argument) =
  parts = string.extract(pattern="^([0-9]+) ([0-9]+) ([0-9]+) (.+)$", argument)
  portail_voice_arm(
    float_of_string(parts[1], default=0.),
    float_of_string(parts[2], default=0.),
    float_of_string(parts[3], default=0.) / 1000.,
    [parts[4]]
  )
end

# <heure> <limite> <durée totale en ms> <son en base64> <son en base64>...
def portail_voice_chain(argument) =
  parts = string.split(separator=" ", argument)
  portail_voice_arm(
    float_of_string(list.nth(default="", parts, 0), default=0.),
    float_of_string(list.nth(default="", parts, 1), default=0.),
    float_of_string(list.nth(default="", parts, 2), default=0.) / 1000.,
    list.map(fun (uri) -> string.base64.decode(uri), list.tl(list.tl(list.tl(parts))))
  )
end

# <heure> <limite> <durée totale en ms> <avance voix en ms>:<avance suivant en ms>:<baisse en dB> <3 sons en base64>
def portail_voice_mix(argument) =
  parts = string.split(separator=" ", argument)
  calage = string.split(separator=":", list.nth(default="", parts, 3))
  voice_lead = float_of_string(list.nth(default="", calage, 0), default=0.) / 1000.
  next_lead = float_of_string(list.nth(default="", calage, 1), default=0.) / 1000.
  duck = float_of_string(list.nth(default="", calage, 2), default=0.)
  portail_voice_arm(
    build=fun (requests, sounds) -> portail_voice_overlap(voice_lead, next_lead, duck, requests, sounds),
    float_of_string(list.nth(default="", parts, 0), default=0.),
    float_of_string(list.nth(default="", parts, 1), default=0.),
    float_of_string(list.nth(default="", parts, 2), default=0.) / 1000.,
    list.map(fun (uri) -> string.base64.decode(uri), list.tl(list.tl(list.tl(list.tl(parts)))))
  )
end

portail_voice.register_command(description="Schedule a Portail voice track mixed over two chosen songs", "mix", portail_voice_mix)
portail_voice.register_command(description="Schedule a Portail voice track", "add", portail_voice_add)
portail_voice.register_command(description="Schedule a Portail voice track between two chosen songs", "chain", portail_voice_chain)
radio = fallback(id="portail_voice_fallback", track_sensitive=true, [portail_voice, radio])
