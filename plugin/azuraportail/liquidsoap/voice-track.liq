# Portail: a dedicated source, before the live fallback and after the AutoDJ crossfade.
portail_voice_generation = ref(0)
portail_voice_live = ref(false)
portail_voice_live_until = ref(0.)
portail_voice_current = ref(null)
portail_voice_occupied_until = ref(0.)
portail_voice = source.dynamic(id="portail_voice", portail_voice_current)

# Prépare tous les sons avant d'armer : s'il en manque un, rien ne part.
def portail_voice_arm(~build=(fun (sounds) -> (sequence(sounds) : source)), due, deadline, length, uris) =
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
      # Cette source passe après la correction de volume de l'AutoDJ : même traitement ici, sinon un titre
      # choisi sort plus bas que les autres quand AutoCue est actif.
      voice = azuracast.apply_amplify(build(sounds))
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

portail_voice.register_command(description="Schedule a Portail voice track", "add", portail_voice_add)
portail_voice.register_command(description="Schedule a Portail voice track between two chosen songs", "chain", portail_voice_chain)
radio = fallback(id="portail_voice_fallback", track_sensitive=true, [portail_voice, radio])
