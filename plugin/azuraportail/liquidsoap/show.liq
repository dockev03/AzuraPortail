# Portail : émission voice-trackée (VT-08), lue son par son. À inclure après voice-track.liq.
# Le plugin envoie les sons quelques minutes à l'avance. S'il se tait, la réserve se vide et l'AutoDJ reprend.
portail_show_token = ref("")
portail_show_generation = ref(-1)
portail_show_opens = ref(0.)
portail_show_closes = ref(0.)

# File sans verrou : les commandes et l'antenne tournent en parallèle. Seules les commandes écrivent la liste et
# la limite d'oubli ; seule l'antenne avance le rang. Un son ne peut donc ni se perdre, ni passer deux fois.
portail_show_sent = ref([])
portail_show_position = ref(-1)
portail_show_last = ref(0)
portail_show_dropped = ref(0)
portail_show_taken = ref(0)
# Dernier rang d'une émission coupée par un direct.
portail_show_cut = ref(0)
def portail_show_waiting() =
  from = max(portail_show_taken(), portail_show_dropped())
  list.filter(fun (e) -> fst(e) > from, portail_show_sent())
end
def portail_show_queue() =
  list.map(snd, portail_show_waiting())
end

def portail_show_number(m, key, default) =
  float_of_string(list.assoc(default="", key, m), default=default)
end

# <c> musique, <s> son joué en entier (écran, chronique), <v> voix.
def portail_show_sound(kind, r, lead, next_lead, duck) =
  m = request.metadata(r)
  length = portail_voice_played(r)
  cue_out = portail_show_number(m, "liq_cue_out", length)
  start_next = portail_show_number(m, "liq_cross_start_next", -1.)
  music = kind == "c"
  cross =
    if not music or not settings.azuracast.enable_crossfade() then 0.
    elsif start_next >= 0. then max(0., cue_out - start_next)
    else settings.azuracast.default_cross()
    end
  sound = source.methods((request.once(r) : source))
  # Longueur du fondu d'entrée et de sortie, nulle tant que le son n'est pas enchaîné à un autre titre.
  fade_in = ref(0.)
  fade_out = ref(0.)
  def level() =
    played = sound.elapsed()
    up = if fade_in() > 0. then played / fade_in() else 1. end
    down = if fade_out() > 0. then (length - played) / fade_out() else 1. end
    max(0., min(1., min(up, down)))
  end
  {
    source=(amplify(override=null, level, azuracast.apply_amplify((sound : source))) : source),
    on_metadata=fun (f) -> sound.on_metadata(synchronous=true, f),
    elapsed=fun () -> sound.elapsed(),
    ready=fun () -> sound.is_ready(),
    skip=fun () -> sound.skip(),
    length=length,
    music=music,
    voice=(kind == "v"),
    lead=lead,
    next_lead=next_lead,
    duck=duck,
    cross=cross,
    wanted_in=portail_show_number(m, "liq_fade_in", settings.azuracast.default_fade()),
    wanted_out=portail_show_number(m, "liq_fade_out", settings.azuracast.default_fade()),
    fade_in=fade_in,
    fade_out=fade_out,
    began=ref(-1.)
  }
end

portail_show_clock = ref(0.)
# Jamais exécuté : donne le type d'un son à des références encore vides.
def portail_show_no_sound() =
  if false then null(portail_show_sound("s", request.create(""), 0., 0., 0.)) else null end
end
portail_show_current = ref(portail_show_no_sound())
portail_show_before = ref(portail_show_no_sound())
portail_show_voice_end = ref(-1000.)
portail_show_duck = ref(0.)
portail_show_side = ref(0)

# Deux pistes de musique pour les fondus, une pour les voix et les écrans, sur un silence qui garde l'antenne
# entre deux sons : sans lui, un trou d'une trame suffirait à rendre la main à l'AutoDJ.
portail_show_rest = source.methods(blank(id="portail_show"))
portail_show_next_a = ref(null)
portail_show_next_b = ref(null)
portail_show_next_c = ref(null)
portail_show_a = source.dynamic(id="portail_show_a", portail_show_next_a)
portail_show_b = source.dynamic(id="portail_show_b", portail_show_next_b)
portail_show_c = source.dynamic(id="portail_show_c", portail_show_next_c)

# Un son est fini quand sa durée est jouée, ou quand il ne donne plus rien. Le décodage démarre après l'envoi :
# un son jamais entendu a quelques secondes pour venir.
def portail_show_ended(sound) =
  heard = sound.elapsed()
  heard >= sound.length - 0.03
  or (not sound.ready() and (heard > 0. or portail_show_clock() - sound.began() > 5.))
end

def portail_show_is_playing() =
  if null.defined(portail_show_current()) then not portail_show_ended(null.get(portail_show_current())) else false end
end

# Baisse de la musique sous une voix superposée : 0,5 s avant et après, linéaire en décibels.
def portail_show_gain() =
  now = portail_show_clock()
  after = max(0., now - portail_show_voice_end())
  before =
    if not list.is_empty(portail_show_queue()) and portail_show_is_playing() then
      head = list.hd(portail_show_queue())
      current = null.get(portail_show_current())
      if head.voice and head.duck < 0. and current.music then
        max(0., current.length - head.lead - current.elapsed())
      else 1. end
    else 1. end
  if after < 0.5 then
    pow(10., portail_show_duck() * (1. - after / 0.5) / 20.)
  elsif before < 0.5 then
    pow(10., list.hd(portail_show_queue()).duck * (1. - before / 0.5) / 20.)
  else 1. end
end

# Une heure stricte attend derrière la mémoire du fondu de l'AutoDJ : quelques secondes d'un titre sans rapport.
# L'émission garde l'antenne pendant que cette mémoire se vide en silence, jusqu'à la sortie du son strict.
portail_show_below = source.methods(radio)
portail_show_strict = ref("")
portail_show_strict_from = ref(-1.)
portail_show_strict_out = ref(false)
portail_show_stepped = ref(-1.)
interrupting_queue.on_metadata(synchronous=true, fun (m) -> portail_show_strict := m["filename"])
portail_show_below.on_metadata(synchronous=true, fun (m) ->
  if portail_show_strict_from() >= 0. and m["filename"] == portail_show_strict() then portail_show_strict_out := true end)

# Vrai tant que l'émission doit laisser l'antenne à l'heure stricte.
def portail_show_yields() =
  if not interrupting_queue.is_ready() then
    portail_show_strict_from := -1.
    portail_show_strict_out := false
    false
  elsif portail_show_strict_out() then
    true
  elsif time() - portail_show_stepped() > 0.5 then
    # L'émission n'est pas à l'antenne : rien à vider.
    portail_show_strict_out := true
    true
  else
    if portail_show_strict_from() < 0. then portail_show_strict_from := portail_show_clock() end
    portail_show_clock() - portail_show_strict_from() > settings.azuracast.default_cross() + 5.
  end
end
def portail_show_drains() =
  portail_show_strict_from() >= 0. and not portail_show_strict_out()
end
portail_show_drain = switch(id="portail_show_drain", track_sensitive=false, [
  (portail_show_drains, (amplify(override=null, 0., (portail_show_below : source)) : source))
])

portail_show_mix = insert_metadata(add(normalize=false, [
  (portail_show_rest : source),
  (amplify(override=null, portail_show_gain, add(normalize=false, [portail_show_a, portail_show_b])) : source),
  portail_show_c,
  (portail_show_drain : source)
]))

def portail_show_start(entry) =
  sound = snd(entry)
  portail_show_taken := fst(entry)
  sound.began := portail_show_clock()
  portail_show_before := portail_show_current()
  portail_show_current := null(sound)
  number = string(fst(entry))
  sound.on_metadata(fun (m) -> portail_show_mix.insert_metadata([("portail_show", number), ...m]))
  if sound.music then
    portail_show_side := 1 - portail_show_side()
    if portail_show_side() == 0 then
      portail_show_next_a := portail_show_a.prepare(sound.source)
    else
      portail_show_next_b := portail_show_b.prepare(sound.source)
    end
  else
    portail_show_next_c := portail_show_c.prepare(sound.source)
    if sound.voice then
      portail_show_voice_end := portail_show_clock() + sound.length
      portail_show_duck := sound.duck
    end
  end
end

# À chaque trame à l'antenne : faut-il lancer le son suivant ? L'horloge n'avance pas pendant une heure stricte.
def portail_show_step() =
  portail_show_clock := portail_show_clock() + settings.frame.duration()
  portail_show_stepped := time()
  waiting = portail_show_waiting()
  if not list.is_empty(waiting) then
    entry = list.hd(waiting)
    head = snd(entry)
    if not null.defined(portail_show_current()) then
      portail_show_start(entry)
    else
      current = null.get(portail_show_current())
      left = current.length - current.elapsed()
      # Le titre d'avant la voix doit être sorti avant l'arrivée du suivant.
      is_clear =
        if null.defined(portail_show_before()) then portail_show_ended(null.get(portail_show_before())) else true end
      if time() >= portail_show_closes() and not current.voice then
        # Fin du créneau : le son en cours finit. Seule une voix garde le titre qui la suit.
        portail_show_taken := portail_show_last()
      elsif portail_show_ended(current) then
        if is_clear then portail_show_start(entry) end
      elsif current.music and head.voice then
        if left <= head.lead then portail_show_start(entry) end
      elsif current.voice and head.music then
        if left <= current.next_lead and is_clear then portail_show_start(entry) end
      elsif current.music and head.music then
        overlap = min(current.cross, min(current.length, head.length) / 2.)
        if overlap > 0. and left <= overlap then
          current.fade_out := min(current.wanted_out, overlap)
          head.fade_in := head.wanted_in
          portail_show_start(entry)
        end
      end
    end
  end
end
portail_show_rest.on_frame(before=true, synchronous=true, portail_show_step)

# Un direct arrête l'émission pour de bon : le compteur des interventions change (voice-track.liq).
def portail_show_open_now() =
  portail_show_token() != ""
  and portail_show_generation() == portail_voice_generation()
  and not portail_voice_live()
  and not azuracast.live_enabled()
end

def portail_show_eligible() =
  portail_show_open_now()
  and not portail_show_yields()
  and (portail_show_is_playing()
    or (not list.is_empty(portail_show_queue()) and time() >= portail_show_opens() and time() < portail_show_closes()))
end

# <jeton> <début> <fin>
def portail_show_open(argument) =
  parts = string.split(separator=" ", argument)
  if portail_voice_live() or azuracast.live_enabled() then
    "live"
  else
    portail_show_dropped := portail_show_last()
    if portail_show_token() != "" and portail_show_generation() != portail_voice_generation() then
      # Un direct a coupé l'émission précédente : la fin de son dernier son ne doit pas ressortir ici.
      portail_show_cut := portail_show_last()
      list.iter(
        fun (sound) -> if null.defined(sound) then null.get(sound).skip() end,
        [portail_show_before(), portail_show_current()]
      )
    end
    portail_show_position := -1
    portail_show_generation := portail_voice_generation()
    portail_show_opens := float_of_string(list.nth(default="", parts, 1), default=0.)
    portail_show_closes := float_of_string(list.nth(default="", parts, 2), default=0.)
    portail_show_token := list.nth(default="", parts, 0)
    "accepted"
  end
end

# <jeton> <position> <avance voix en ms>:<avance suivant en ms>:<baisse en dB> <son> <son>... Un son : c, s ou v, puis base64.
# Tout le groupe ou rien : une voix ne passe jamais contre un autre titre.
def portail_show_push(argument) =
  parts = string.split(separator=" ", argument)
  calage = string.split(separator=":", list.nth(default="", parts, 2))
  lead = float_of_string(list.nth(default="", calage, 0), default=0.) / 1000.
  next_lead = float_of_string(list.nth(default="", calage, 1), default=0.) / 1000.
  duck = float_of_string(list.nth(default="", calage, 2), default=0.)
  if list.hd(default="", parts) != portail_show_token() or not portail_show_open_now() then
    "closed"
  elsif string.sub(list.nth(default="", parts, 3), start=0, length=1) == "v"
    and not portail_show_is_playing() and list.is_empty(portail_show_queue()) then
    # L'AutoDJ a repris l'antenne : la voix passerait contre un autre titre.
    "late"
  else
    asked = list.map(
      fun (p) -> (string.sub(p, start=0, length=1), request.create(string.base64.decode(string.sub(p, start=1, length=string.length(p) - 1)))),
      list.tl(list.tl(list.tl(parts)))
    )
    if not list.for_all(fun (p) -> request.resolve(snd(p), timeout=settings.azuracast.request_timeout()) and portail_voice_played(snd(p)) > 0., asked) then
      list.iter(fun (p) -> request.destroy(snd(p)), asked)
      "unavailable"
    else
      sounds = list.map(fun (p) -> portail_show_sound(fst(p), snd(p), lead, next_lead, duck), asked)
      numbered = list.mapi(fun (i, s) -> (portail_show_last() + i + 1, s), sounds)
      portail_show_sent := list.append(portail_show_waiting(), numbered)
      portail_show_last := portail_show_last() + list.length(sounds)
      portail_show_position := int_of_string(list.nth(default="", parts, 1), default=-1)
      "accepted"
    end
  end
end

# <jeton> <open|live|closed> <dernière position reçue> <sons en attente ou à l'antenne> <secondes en réserve>
def portail_show_status(_) =
  playing = portail_show_is_playing()
  left = if playing then null.get(portail_show_current()).length - null.get(portail_show_current()).elapsed() else 0. end
  waiting = if time() < portail_show_closes() or playing then portail_show_queue() else [] end
  reserve = list.fold(fun (sum, s) -> sum + s.length, left, waiting)
  state = portail_show_token() == "" ? "closed" : (portail_show_open_now() ? "open" : "live")
  token = portail_show_token() == "" ? "-" : portail_show_token()
  "#{token} #{state} #{portail_show_position()} #{list.length(waiting) + (playing ? 1 : 0)} #{int(reserve)}"
end

# <jeton> : oublie ce qui n'a pas commencé.
def portail_show_close(argument) =
  if argument == portail_show_token() then
    portail_show_dropped := portail_show_last()
  end
  "accepted"
end

portail_show = switch(id="portail_show_gate", track_sensitive=false, [(portail_show_eligible, (portail_show_mix : source))])
portail_show_rest.register_command(description="Open a Portail show", "open", portail_show_open)
portail_show_rest.register_command(description="Queue sounds of a Portail show", "push", portail_show_push)
portail_show_rest.register_command(description="State of the Portail show", "status", portail_show_status)
portail_show_rest.register_command(description="Forget the waiting sounds of a Portail show", "close", portail_show_close)
radio = fallback(id="portail_voice_fallback", track_sensitive=true, [portail_voice, portail_show, (portail_show_below : source)])

# En rouvrant une source, Liquidsoap répète son dernier titre annoncé. C'est voulu après une heure stricte, mais au
# début d'une émission ce serait la fin de la précédente : un passage qui n'a pas eu lieu. Il est effacé.
def portail_show_announced(m) =
  number = int_of_string(m["portail_show"], default=0)
  if number > 0 and (number != portail_show_taken() or number <= portail_show_cut()) then [] else m end
end
radio = metadata.map(id="portail_show_announced", update=false, strip=true, insert_missing=false, portail_show_announced, radio)
