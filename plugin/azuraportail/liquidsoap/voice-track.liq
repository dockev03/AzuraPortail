# Portail: a dedicated source, before the live fallback and after the AutoDJ crossfade.
portail_voice_generation = ref(0)
portail_voice_live = ref(false)
portail_voice_live_until = ref(0.)
portail_voice_current = ref(null)
portail_voice_occupied_until = ref(0.)
portail_voice = source.dynamic(id="portail_voice", portail_voice_current)

def portail_voice_add(argument) =
  parts = string.extract(pattern="^([0-9]+) ([0-9]+) ([0-9]+) (.+)$", argument)
  due = float_of_string(parts[1], default=0.)
  deadline = float_of_string(parts[2], default=0.)
  length = float_of_string(parts[3], default=0.) / 1000.
  generation = portail_voice_generation()
  if deadline <= time() or portail_voice_live() or azuracast.live_enabled() or portail_voice_live_until() >= due then
    "expired_or_live"
  elsif portail_voice_occupied_until() > time() then
    "busy"
  else
    r = request.create(parts[4])
    if request.resolve(r, timeout=5.) then
      if generation != portail_voice_generation() or portail_voice_live() or azuracast.live_enabled() or deadline <= time() then
        request.destroy(r)
        "expired_or_live"
      else
        started = ref(false)
        interrupted = ref(false)
        voice = request.once(r)
        voice.on_track(synchronous=true, fun (_) -> begin
          portail_voice_occupied_until := time() + length
          started := true
        end)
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
    else
      request.destroy(r)
      "unavailable"
    end
  end
end

portail_voice.register_command(description="Schedule a Portail voice track", "add", portail_voice_add)
radio = fallback(id="portail_voice_fallback", track_sensitive=true, [portail_voice, radio])
