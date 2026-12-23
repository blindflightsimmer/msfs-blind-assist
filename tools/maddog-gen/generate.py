"""Builds MSFSBlindAssist/Resources/maddog_control_map.json from the curated tables below.

  python generate.py ["<package>/SimObjects/Airplanes/MaddogX20thNV/common/model/MaddogX_interior.xml"]

Position names were read from the cockpit lettering and the DC-9-80 Operations Manual; which command value gives
which position was MEASURED on the running aircraft (MD-82, v2.1.283, 2026-12-12). With the interior XML given, every
variable and click event named here is checked against the aircraft's own behaviour file.
"""
import json
import os
import re
import sys

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'MSFSBlindAssist', 'Resources', 'maddog_control_map.json')
controls, sections = [], []


def section(name):
    sections.append({'name': name, 'panels': []})


def panel(name):
    if name not in sections[-1]['panels']:
        sections[-1]['panels'].append(name)


def add(key, label, kind, **k):
    assert not any(c['key'] == key for c in controls), key
    controls.append({'key': key, 'section': sections[-1]['name'], 'panel': sections[-1]['panels'][-1], 'label': label,
                     'kind': kind, **{a: b for a, b in k.items() if b is not None}})


def sel(var, label, pos, set_id=None, params=None, click=None, turn=None):
    """A switch. pos: {state: label}. params: {state: command value} (default: the state itself). click: 'group:event',
    turn='wheel' when that spot is a knob the mouse wheel turns."""
    add('MDX_' + var, label, 'select', var=var, click=click, set=set_id, turn=turn,
        positions=[{'value': s, 'label': l, **({'param': (params or {}).get(s, s)} if set_id else {})} for s, l in pos.items()])


def knob(var, label, click, top=100):
    """A knob turned by its wheel against its own read-back: 0-100 in quarters (the display knobs stop at 75), or 0-10 (the audio panels) in fifths."""
    add('MDX_' + var, label, 'level', var=var, click=click,
        positions=[{'value': v, 'label': f'{round(v * 20 / top) * 5} percent' if v else 'Off'} for v in {100: (0, 25, 50, 75, 100), 75: (0, 19, 38, 57, 75)}.get(top, (0, 2, 4, 6, 8, 10))])


def btn(name, label, click=None, set_id=None, param=1, hold=None, turn=None):
    """A push: a click, a command, or one wheel notch (turn='up'/'down'); hold = how long it is held, in ms."""
    add('MDX_B_' + name, label, 'button', click=click, set=set_id, param=param if set_id else None, hold=hold, turn=turn)


def lamp(var, label, words=None):
    add('MDX_' + var, label, 'status', var=var, positions=[{'value': v, 'label': l} for v, l in (words or {}).items()] or None)


def value(var, label, unit='number'):
    add('MDX_' + var, label, 'status', var=var, unit=unit)


OFFON = {0: 'Off', 1: 'On'}
GUARD = {0: 'Closed', 1: 'Open'}

# ------------------------------------------------------------------ glareshield
section('Glareshield')
panel('Warnings')
btn('MASTER_WARN', 'Master warning reset', click='CM1_glear:1')
btn('MASTER_CAUT', 'Master caution reset', click='CM1_glear:2')
btn('FMA_RESET', 'FMA reset', set_id=70059)
btn('GS_INHIBIT', 'Below glideslope inhibit', click='CM1_belowgs:0')
btn('STICK_PUSHER', 'Stick pusher inhibit', click='CM1_glear:3')
btn('FIRE_BELL_OFF', 'Fire bell off', click='fire:3', hold=300)
lamp('CM1_masterwarn_adv1', 'Master warning')
lamp('CM1_mastercaut_adv1', 'Master caution')
lamp('CM1_stickpush_adv1', 'Stick pusher')
lamp('CM1_belowgs_adv1', 'Below glideslope')
lamp('CM1_gpws_adv1', 'GPWS pull up')
lamp('CM1_wndshr_adv1', 'Windshear')

panel('Thrust Rating Panel')
RATINGS = ((1, 'to', 'Takeoff'), (2, 'toflx', 'Takeoff flex'), (6, 'ga', 'Go around'), (5, 'mct', 'Maximum continuous'),
           (3, 'cl', 'Climb'), (4, 'cr', 'Cruise'), (7, 'eprsel', 'EPR select'))
for n, v, l in RATINGS:
    btn('TRP_' + v.upper(), f'{l} thrust rating select', set_id=69740, param=n)
btn('TRP_TEMP_UP', 'Assumed temperature or EPR, up one', click='trp:0', turn='up')
btn('TRP_TEMP_DN', 'Assumed temperature or EPR, down one', click='trp:0', turn='down')
btn('TRP_TEST', 'Thrust rating panel test', click='trp:7', hold=1500)
for n, v, l in RATINGS:
    lamp(f'trp_{v}_adv1', f'{l} rating')
lamp('trp_nomode_adv1', 'No mode light')
sel('art_guard1', 'Automatic reserve thrust guard', GUARD, click='art:0')
sel('art_switch1', 'Automatic reserve thrust', {0: 'Auto', 1: 'Off'}, click='art:1')
lamp('art_ready_adv1', 'Automatic reserve thrust ready')
lamp('art_fired_adv1', 'Automatic reserve thrust on')

for c, who, e in (('CM1', 'Captain', 69907), ('CM2', 'First Officer', 69919)):
    panel(f'EFIS {who}')
    sel(f'{c}_ctrl_mode_knob1', 'Navigation display mode', dict(enumerate(('Rose', 'Arc', 'Map', 'Plan'))), e + 5)
    sel(f'{c}_ctrl_range_knob1', 'Navigation display range', dict(enumerate(f'{r} miles' for r in (10, 20, 40, 80, 160, 320))), e + 4)
    sel(f'{c}_ctrl_navrad_switch1', 'Navigation source', {0: 'Navigation', 1: 'Radio'}, 70010 if c == 'CM1' else 70011, {0: 1, 1: 0})
    sel(f'{c}_ctrl_adf1_knob1', 'ADF 1 pointer', OFFON, e + 6)
    sel(f'{c}_ctrl_adf2_knob1', 'ADF 2 pointer', OFFON, e + 7)
    for v, l, n in (('WPT', 'Waypoints', 8), ('DATA', 'Route data', 9), ('ARPT', 'Airports', 10), ('NAID', 'Navaids', 11)):
        sel(f'{c}_ctrl_{v}_adv1', f'{l} on the display', OFFON, e + n)
    btn(f'{c}_DH_UP', 'Decision height up one', click=f'{c}_efisctrl:0', turn='up')
    btn(f'{c}_DH_DN', 'Decision height down one', click=f'{c}_efisctrl:0', turn='down')
    btn(f'{c}_EFIS_TEST', 'EFIS test', click=f'{c}_efisctrl:4', hold=1500)
    sel(f'{c}_rmi_switch1', 'RMI single pointer', {0: 'VOR', 1: 'ADF'}, 69945 if c == 'CM1' else 69947)
    sel(f'{c}_rmi_switch2', 'RMI double pointer', {0: 'VOR', 1: 'ADF'}, 69946 if c == 'CM1' else 69948)
    sel(f'{c}_staticair_switch1', 'Static air', {0: 'Normal', 1: 'Alternate'}, click=f'{c}_lateral:9')
    knob(f'{c}_efisctrl_knob4', 'PFD brightness', f'{c}_efisctrl:3', top=75)
    knob(f'{c}_efisctrl_knob2', 'Navigation display brightness', f'{c}_efisctrl:1', top=75)
    knob(f'{c}_efisctrl_knob3', 'Weather radar picture brightness', f'{c}_efisctrl:2', top=75)

panel('Exterior Lights')
WING = {0: 'Retracted', 1: 'Extended, off', 2: 'Extended, on'}
sel('CM1_winglightl_switch1', 'Left wing landing light', WING, 69642)
sel('CM1_winglightr_switch1', 'Right wing landing light', WING, 69643)
sel('CM1_noselight_switch1', 'Nose lights', {0: 'Off', 1: 'Dim', 2: 'Bright'}, 69644)
sel('CM2_floodlightl_switch1', 'Left ground flood light', OFFON, 69645)
sel('CM2_floodlightr_switch1', 'Right ground flood light', OFFON, 69646)
sel('CM2_wingnacl_switch1', 'Wing and nacelle lights', {0: 'Off', 1: 'Right only', 2: 'Both'}, 69647)
sel('CM2_anticollision_switch1', 'Anti-collision light', OFFON, 69648)
sel('CM2_strobe_switch1', 'Position and strobe lights', {0: 'Off', 1: 'Position', 2: 'Position and strobe'}, 69649)
sel('ovhd_logo_light_switch1', 'Logo lights', OFFON, 69650)

# ------------------------------------------------------------------ overhead
section('Overhead')
panel('Electrical')
sel('ovhd_batt_switch1', 'Battery', {0: 'Off', 1: 'On', 2: 'On and locked'}, 69833)
GEN = {0: 'Reset', 1: 'Off', 2: 'On'}
sel('ovhd_L_gen_switch1', 'Left generator', GEN, 69816, click='overhead:30')
sel('ovhd_R_gen_switch1', 'Right generator', GEN, 69818, click='overhead:32')
sel('ovhd_apu_gen_switch1', 'APU generator', {0: 'Reset', 1: 'Normal'}, 69817, click='overhead:31')
sel('ovhd_L_apu_switch1', 'APU power, left bus', OFFON, 69820)
sel('ovhd_R_apu_switch1', 'APU power, right bus', OFFON, 69821)
sel('ovhd_L_ext_switch1', 'External power, left bus', OFFON, 69822)
sel('ovhd_R_ext_switch1', 'External power, right bus', OFFON, 69823)
sel('ovhd_ac_busxtie_switch1', 'AC bus crosstie', {0: 'Auto', 1: 'Open'}, 69825, {0: 1, 1: 0})
sel('ovhd_dc_busxtie_switch1', 'DC bus crosstie', {0: 'Open', 1: 'Closed'}, 69826)
sel('ovhd_galley_switch1', 'Galley power', OFFON, 69824)
sel('ovhd_emerg_pwr_switch1', 'Emergency power', OFFON, 69835)
sel('ovhd_ac_volts_sel_switch1', 'AC and DC meter selector', {i: f'Position {i + 1}' for i in range(5)}, 69819)
for s, l, g, e in (('L', 'Left', 25, 26), ('R', 'Right', 27, 28)):
    sel(f'ovhd_{s}_csd_guard_switch1', f'{l} CSD disconnect guard', GUARD, click=f'overhead:{g}')
    btn(f'CSD_{s}', f'{l} CSD disconnect (cannot be reconnected in flight)', click=f'overhead:{e}', hold=600)
btn('XTIE_RESET', 'AC crosstie lockout reset', set_id=70014)
lamp('ovhd_apu_bus_adv1', 'APU power available')
lamp('ovhd_ext_bus_adv1', 'External power available')
lamp('ovhd_L_apu_bus_adv1', 'Left bus on APU')
lamp('ovhd_R_apu_bus_adv1', 'Right bus on APU')
lamp('ovhd_L_ext_bus_adv1', 'Left bus on external power')
lamp('ovhd_R_ext_bus_adv1', 'Right bus on external power')
lamp('ovhd_emerg_pwr_adv1', 'Emergency power in use')
value('ovhd_acvolts_needle1', 'AC volts', 'volts')
value('ovhd_freq_cps_needle1', 'AC frequency', 'hertz')

panel('Ground Service')
sel('ovhd_gnd_apu_switch1', 'Ground service bus from APU', OFFON, 69793)
sel('ovhd_gnd_ext_switch1', 'Ground service bus from external power', OFFON, 69794)
sel('ovhd_interphone_switch1', 'Maintenance interphone', OFFON, 69795)
lamp('ovhd_gnd_apu_avail_adv1', 'APU power available to ground service')
lamp('ovhd_gnd_ext_avail_adv1', 'External power available to ground service')
lamp('ovhd_gnd_apu_adv1', 'Ground service on APU')
lamp('ovhd_gnd_ext_adv1', 'Ground service on external power')

panel('APU')
sel('ovhd_apu_master_switch1', 'APU master', {0: 'Off', 1: 'Run', 2: 'Start'}, 69831)
sel('ovhd_apu_air_switch1', 'APU air', {0: 'Off', 1: 'On', 2: 'Air conditioning colder'}, 69830)
sel('ovhd_apu_prof_switch1', 'APU profile', {0: 'Normal', 1: 'Economy'}, 69834)
sel('ovhd_apu_doors_guard_switch1', 'APU doors guard', {0: 'Closed', 100: 'Open'}, click='overhead:44')
sel('ovhd_apu_doors_switch1', 'APU doors', {i: f'Position {i + 1}' for i in range(3)}, 69832)
sel('ovhd_apu_fire_cont_switch1', 'APU fire control', {1: 'Normal', 0: 'Off and agent arm'}, 69829, click='overhead:47')
btn('APU_AGENT1', 'APU fire agent 1 discharge', click='overhead:48')
btn('APU_AGENT2', 'APU fire agent 2 discharge', click='overhead:49')
value('ovhd_apu_temp_needle1', 'APU exhaust temperature gauge')
value('ovhd_apu_needle2', 'APU speed gauge', 'percent')
lamp('eoap_b_adv3', 'APU starter on')
lamp('eoap_b_adv7', 'APU fire')

panel('Fuel and Ignition')
sel('ovhd_L_aft_pump_switch1', 'Left tank aft pump', OFFON, 69842)
sel('ovhd_L_fwd_pump_switch1', 'Left tank forward pump', OFFON, 69848)
# Three positions. The MD-82 rests at 0 (off) and its command works; the MD-83 and MD-88 rest at 1 (off: their cold and
# dark panel state reads 1) and only a click moves them, left to 2 (on), right back to 1 (measured on the MD-88, SP1,
# 2026-12-21: commands 69843/69849 did nothing). The definition sends a pick of Off to 1 on those two.
CTR = {0: 'Off', 1: 'Off', 2: 'On'}
sel('ovhd_ctr_aft_pump_switch1', 'Center tank aft pump', CTR, 69843, {0: 0, 1: None, 2: 1}, click='overhead:12')
sel('ovhd_ctr_fwd_pump_switch1', 'Center tank forward pump', CTR, 69849, {0: 0, 1: None, 2: 1}, click='overhead:9')
sel('ovhd_R_aft_pump_switch1', 'Right tank aft pump', OFFON, 69844)
sel('ovhd_R_fwd_pump_switch1', 'Right tank forward pump', OFFON, 69850)
for v, l, i, e in (('fwd_A', 'Forward auxiliary tank pump A, MD-83', 70003, 129), ('fwd_B', 'Forward auxiliary tank pump B, MD-83', 70004, 130),
                   ('aft_A', 'Aft auxiliary tank pump A, MD-83', 70005, 131), ('aft_B', 'Aft auxiliary tank pump B, MD-83', 70006, 132)):
    sel(f'ovhd_aux_{v}_pump_switch1', l, OFFON, i, click=f'overhead:{e}')
sel('ovhd_start_pump_switch1', 'Start pump', {1: 'Off', 0: 'On'}, 69836, {0: 1, 1: 0})
sel('ovhd_ign_switch1', 'Engine ignition', {0: 'System A', 1: 'Off', 2: 'System B', 3: 'Both', 4: 'Override'}, 69837)   # SYS A is left of OFF on the knob
btn('FUEL_HEAT_L', 'Left fuel heat', click='overhead:2')
btn('FUEL_HEAT_R', 'Right fuel heat', click='overhead:3')
lamp('eoap_a_adv5', 'Left fuel heat on')
lamp('eoap_c_adv5', 'Right fuel heat on')

panel('Engine Start')
for s, l, g, e, i in (('L', 'Left', 4, 5, 69840), ('R', 'Right', 6, 7, 69841)):
    sel(f'ovhd_{s}_eng_guard_switch1', f'{l} engine start guard', GUARD, click=f'overhead:{g}')
    # one command for guard and switch: 0 guard closed, 1 guard open, 2 switch on (measured)
    sel(f'ovhd_{s}_eng_start_switch1', f'{l} engine start switch', OFFON, i, {0: 1, 1: 2}, click=f'overhead:{e}')
value('ovhd_pneu_press_needle1', 'Pneumatic pressure', 'psi')

panel('Anti-Ice')
METER = {0: 'Off', 9: 'Captain', 8: 'First officer', 7: 'Auxiliary', 6: 'Rudder limiter', 5: 'Stall', 4: 'RAT probe', 3: 'Tail'}
sel('ovhd_meter_sel_switch1', 'Pitot heat and meter selector', METER, 69854, {0: 0, 9: 1, 8: 2, 7: 3, 6: 4, 5: 5, 4: 6, 3: 7})
sel('ovhd_L_airfoil_switch1', 'Left airfoil ice protection', OFFON, 69855, {0: 0, 1: 1})
sel('ovhd_R_airfoil_switch1', 'Right airfoil ice protection', OFFON, 69855, {0: 2, 1: 3})
btn('TAIL_DEICE', 'Tail de-ice', click='overhead:20')
sel('ovhd_wind_anti_fog_switch1', 'Windshield anti-fog', OFFON, 69857)
sel('ovhd_wind_anti_ice_switch1', 'Windshield anti-ice', OFFON, 69858)
sel('ovhd_L_eng_antiice_switch1', 'Left engine anti-ice', OFFON, 69859)
sel('ovhd_R_eng_antiice_switch1', 'Right engine anti-ice', OFFON, 69860)
sel('ovhd_ice_fod_switch1', 'Ice FOD alert', {1: 'Normal', 2: 'Test', 0: 'Reset'}, 69887, {0: 2, 1: 1, 2: 0})
sel('ovhd_wiper_switch1', 'Windshield wipers', {0: 'Park', 1: 'Off', 2: 'Slow', 3: 'Fast'}, 69862)
lamp('eoap_a_adv4', 'Left engine anti-ice on')
lamp('eoap_c_adv4', 'Right engine anti-ice on')
lamp('eoap_b_adv4', 'Wing anti-ice on')
lamp('eoap_b_adv5', 'Tail de-ice on')
lamp('eoap_b_adv6', 'Tail compartment temperature high')
value('ovhd_heater_cur_needle1', 'Heater current gauge')

panel('Air Conditioning')
SUPPLY = {0: 'Off', 1: 'High pressure bleed off', 2: 'Auto'}
sel('ovhd_L_airsupply_switch1', 'Left air conditioning supply', SUPPLY, 69875)
sel('ovhd_R_airsupply_switch1', 'Right air conditioning supply', SUPPLY, 69876)
sel('ovhd_aircond_shut_switch1', 'Air conditioning shutoff', {0: 'Auto', 1: 'Override'}, 69866)
sel('ovhd_ram_air_switch1', 'Ram air', {0: 'Off', 1: 'On'}, 69865, {0: 1, 1: 0})
sel('ovhd_radio_rack_switch1', 'Radio rack cooling', {0: 'Venturi', 1: 'Fan'}, 69878)
for w, l, e in (('ckpt', 'Cockpit', 53), ('cabin', 'Cabin', 56)):
    btn(f'{w.upper()}_WARM', f'{l} temperature warmer', click=f'overhead:{e}', turn='up')
    btn(f'{w.upper()}_COLD', f'{l} temperature colder', click=f'overhead:{e}', turn='down')
    value(f'ovhd_{w}_temp_knob1', f'{l} temperature knob')
value('ovhd_temp_needle1', 'Cabin temperature gauge', 'degrees')

panel('Pressurization')
sel('ovhd_press_cabin_stby_switch1', 'Cabin pressure controller', {1: 'Primary', 0: 'Standby'}, 69870, {1: 0, 0: 1}, click='overhead:57')
btn('LDG_ALT_UP', 'Landing altitude up', click='overhead:60', turn='up')
btn('LDG_ALT_DN', 'Landing altitude down', click='overhead:60', turn='down')
btn('LDG_BARO_UP', 'Landing barometric setting up', click='overhead:59', turn='up')
btn('LDG_BARO_DN', 'Landing barometric setting down', click='overhead:59', turn='down')
btn('CAB_RATE_UP', 'Cabin rate limit up', click='overhead:58', turn='up')
btn('CAB_RATE_DN', 'Cabin rate limit down', click='overhead:58', turn='down')
btn('PRESS_LOCKOUT', 'Cabin pressure transfer lockout reset', click='overhead:121')
btn('FLOW_TEST', 'Flow light test', click='overhead:122', hold=1000)
btn('PRESS_LEVER', 'Cabin pressure manual control lever', click='pedestal:14')
lamp('ovhd_press_cabin_stby_adv1', 'Standby controller on')
lamp('ovhd_press_cabin_flow_adv1', 'Flow light')
lamp('ovhd_press_cabin_transfer_adv1', 'Transfer lockout')
value('ovhd_cab_alt_needle1', 'Cabin altitude gauge')
value('ovhd_cabin_climb_needle1', 'Cabin climb gauge')
lamp('eoap_c_adv6', 'Cabin altitude warning')
lamp('eoap_c_adv3', 'Cabin oxygen on')

panel('Signs and Emergency Lights')
SIGN = {1: 'Off', 0: 'Auto', 2: 'On'}
sel('ovhd_seat_belt_switch1', 'Seat belt signs', SIGN, 69853, {1: 0, 2: 1, 0: 2})
sel('ovhd_no_smoke_switch1', 'No smoking signs', SIGN, 69852, {1: 0, 2: 1, 0: 2})
sel('ovhd_emer_light_switch1', 'Emergency lights', {0: 'Off', 1: 'Armed', 2: 'On'}, 69851, {0: 0, 2: 1, 1: 2})
lamp('ovhd_emer_light_adv1', 'Emergency lights not armed')

panel('Interior Lights')
knob('ovhd_panel_light_knob1', 'Overhead panel lights', 'overhead:78')
knob('ovhd_flood_light_knob1', 'Overhead flood lights', 'overhead:79')
sel('ovhd_thstorm_switch1', 'Thunderstorm lights', OFFON, 69890)
sel('ovhd_ckpt_flood_switch1', 'Cockpit flood lights', {0: 'Off', 1: 'On', 2: 'Alternate thunderstorm'}, 69891)
sel('ovhd_ckt_bkr_switch1', 'Circuit breaker lights', {0: 'Off', 1: 'Dim', 2: 'Bright'}, 69892)
sel('ovhd_stby_comp_switch1', 'Standby compass light', {0: 'Off', 1: 'Dim', 2: 'Bright'}, 69893)
for c, l in (('CM1', 'Captain'), ('CM2', 'First officer')):
    knob(f'{c}_panel_light_knob1', f'{l} panel lights', f'{c}_lateral:10')
    knob(f'{c}_panel_flood_knob1', f'{l} flood lights, inner knob', f'{c}_lateral:12')
    knob(f'{c}_panel_flood_knob2', f'{l} flood lights, outer knob', f'{c}_lateral:13')
    knob(f'{c}_map_light_knob1', f'{l} map light', f'{c}_lateral:21')
knob('center_panel_light_knob2', 'Center instrument panel lights', 'radio:35')
knob('center_panel_light_knob1', 'Pedestal panel lights', 'radio:34')
knob('center_flood_light_knob1', 'Center flood lights', 'radio:37')
btn('LIGHTS_TEST', 'Annunciator lights test', set_id=69863, hold=2000)

panel('Flight Controls and Warning Tests')
sel('ovhd_yaw_damp_switch1', 'Yaw damper', {0: 'Off', 1: 'On', 2: 'Override'}, 69883)
# command 1 = normal (reads 0, no message), 2 = override (reads 1); 0 also reads 0 but lights MACH TRIM INOP (measured)
sel('ovhd_mach_trim_comp_switch1', 'Mach trim compensator', {0: 'Normal', 1: 'Override'}, 69885, {0: 1, 1: 2})
sel('ovhd_antiskid_switch1', 'Anti-skid', {0: 'Off', 1: 'Armed', 2: 'Test'}, 69881)
btn('STALL_TEST1', 'Stall system 1 test', set_id=69882, param=1, hold=3000)
btn('STALL_TEST2', 'Stall system 2 test', set_id=69882, param=2, hold=3000)
btn('VMO_TEST1', 'Maximum speed warning 1 test', set_id=69884, param=1, hold=2000)
btn('VMO_TEST2', 'Maximum speed warning 2 test', set_id=69884, param=2, hold=2000)
btn('WINDSHEAR_TEST', 'Windshear test', set_id=69894, hold=1500)
sel('ovhd_ground_prox_guard_switch1', 'Ground proximity guard', GUARD, click='overhead:93')
sel('ovhd_ground_prox_switch1', 'Ground proximity warning', {0: 'Flap override', 1: 'Normal', 2: 'Test'}, 69895, click='overhead:94')
btn('EGPWS_ON1', 'Terrain on captain display', click='CM1_egpws:0')
btn('EGPWS_ON2', 'Terrain on first officer display', click='CM2_egpws:0')
btn('EGPWS_OVRD', 'Terrain override', click='CM1_egpws:2')
lamp('CM1_egpws_on_adv1', 'Terrain shown to the captain')
lamp('CM1_egpws_ovrd_adv1', 'Terrain override on')
lamp('CM1_egpws_inop_adv1', 'Terrain inoperative')

panel('Transfer Selectors')
XFR = {1: 'Normal', 0: 'Both on 1', 2: 'Both on 2'}
for v, l, i in (('cadc', 'Air data computer', 69806), ('fd_cmd', 'Flight director command', 69807), ('fms', 'FMS', 69809),
                ('efis', 'EFIS', 69810), ('radio_nav', 'Radio navigation', 69811)):
    sel(f'ovhd_{v}_knob1', l + ' selector', XFR, i, {1: 0, 0: 1, 2: 2})
sel('ovhd_ahrs_knob1', 'AHRS selector', {1: 'Normal', 0: 'Captain on auxiliary', 2: 'First officer on auxiliary'}, 69808, {1: 0, 2: 1, 0: 2})
sel('ovhd_eng_sync_knob1', 'Engine synchronizer', {0: 'N1', 1: 'Off', 2: 'N2'}, 69812)

panel('Door and Calls')
sel('ovhd_door_knob1', 'Flight deck door', {0: 'Unlocked', 1: 'Auto', 2: 'Deny'}, 69861)
btn('ATT_CALL', 'Attendant call', click='overhead:80')
btn('ATT_RESET', 'Attendant call reset', click='overhead:81')
btn('MECH_CALL', 'Mechanic call', click='overhead:118', hold=800)
btn('PA', 'Public address', click='overhead:134')
lamp('ovhd_door_autolock_adv1', 'Door auto unlock light')
lamp('ovhd_door_lockfail_adv1', 'Door lock fail light')
lamp('ovhd_att_call_adv1', 'Attendant call light')
lamp('ovhd_pa_adv1', 'Public address light')

panel('Recorders')
btn('CVR_TEST', 'Cockpit voice recorder test', click='overhead:99', hold=2000)
btn('CVR_ERASE', 'Cockpit voice recorder erase', click='overhead:100')
btn('FDR_TEST', 'Flight recorder ground test', set_id=69805, hold=2000)
btn('FDR_EVENT', 'Flight recorder event', click='overhead:77')
btn('FDR_INSERT', 'Flight recorder insert', click='overhead:76')
lamp('ovhd_cvr_test_adv1', 'Voice recorder test light')
for v, l in (('dfdr', 'DFDR light'), ('fdau', 'FDAU light'), ('pmr', 'PMR light'), ('tapelow', 'Tape low light')):
    lamp(f'ovhd_fdr_{v}_adv1', l)

panel('Fire Detection')
LOOP = {0: 'Loop A', 1: 'Both', 2: 'Loop B'}
sel('ovhd_L_eng_loop_switch1', 'Left engine fire loops', LOOP, 69796)
sel('ovhd_R_eng_loop_switch1', 'Right engine fire loops', LOOP, 69797)
sel('ovhd_apu_loop_switch1', 'APU fire loops', LOOP, 69798)
btn('LOOP_A_TEST', 'Fire loop A test', click='fire:2', hold=2500)
btn('LOOP_B_TEST', 'Fire loop B test', click='fire:4', hold=2500)
for v, l in (('L_eng', 'Left engine'), ('R_eng', 'Right engine'), ('apu', 'APU')):
    for k in 'AB':
        lamp(f'ovhd_{v}_loop{k}_adv1', f'{l} loop {k} light')

panel('Cargo Fire')
btn('CARGO_TEST', 'Cargo fire test', click='overhead:111', hold=2500)
btn('CARGO_RESET', 'Cargo fire reset', click='overhead:113')
sel('ovhd_cargo_mask_knob1', 'Cargo fire compartment selector', {0: 'Off', 1: 'Forward', 2: 'Mid', 3: 'Aft'}, 69801)
for n in (1, 2):
    sel(f'ovhd_cargo_dsch_guard_switch{n}', f'Cargo agent {n} guard', GUARD, click=f'overhead:{112 + 2 * n}')
    btn(f'CARGO_DSCH{n}', f'Cargo agent {n} discharge', click=f'overhead:{113 + 2 * n}')
for v, l in (('fire', 'Cargo fire'), ('armed', 'Cargo agent armed'), ('fwd', 'Forward compartment selected'), ('mid', 'Mid compartment selected'),
             ('aft', 'Aft compartment selected'), ('fwd_det_A', 'Forward smoke loop A'), ('fwd_det_B', 'Forward smoke loop B'),
             ('mid_det_A', 'Mid smoke loop A'), ('mid_det_B', 'Mid smoke loop B'), ('aft_det_A', 'Aft smoke loop A'), ('aft_det_B', 'Aft smoke loop B')):
    lamp(f'ovhd_cargo_{v}_adv1', l)

# ------------------------------------------------------------------ main panel
section('Main Instrument Panel')
panel('Overhead Annunciator')
for v, l, e in (('UP', 'Cue up', 1), ('DOWN', 'Cue down', 0), ('ELEC', 'Electrical messages', 2), ('ICE', 'Ice messages', 3), ('ENG', 'Engine messages', 4),
                ('CTRL', 'Flight control messages', 5), ('MISC', 'Miscellaneous messages', 6), ('HYD', 'Hydraulic messages', 7),
                ('MON', 'Monitor messages', 8), ('DOOR', 'Door messages', 9)):
    btn('EOAP_' + v, l, click=f'eoap:{e}')
for v, l in (('a_adv1', 'AHRS 1 basic mode'), ('b_adv1', 'AHRS 2 basic mode'), ('c_adv1', 'AHRS 3 basic mode'), ('a_adv2', 'Elevator power on'),
             ('c_adv2', 'Rudder travel unrestricted'), ('a_adv6', 'Cargo fire warning'), ('a_adv7', 'DC emergency power off'), ('c_adv7', 'AC emergency power off')):
    lamp('eoap_' + v, l)

panel('Hydraulics')
PUMP = {0: 'Off', 1: 'Low', 2: 'High'}
sel('CM2_hyd_switch1', 'Left engine hydraulic pump', PUMP, 69785)
sel('CM2_hyd_switch2', 'Right engine hydraulic pump', PUMP, 69786)
sel('CM2_hyd_switch3', 'Hydraulic transfer pump', {1: 'Off', 0: 'On'}, 69788, {1: 0, 0: 1})
sel('CM2_hyd_switch4', 'Auxiliary hydraulic pump', {1: 'Off', 0: 'On', 2: 'Override'}, 69787, {1: 0, 0: 1, 2: 2})
lamp('esdp_hyd_low_adv1', 'Left hydraulic pressure low')
lamp('esdp_hyd_low_adv2', 'Right hydraulic pressure low')

panel('Landing Gear and Brakes')
add('MDX_GEAR', 'Landing gear lever', 'select', var='gear_handle', special='gear', positions=[{'value': 1, 'label': 'Up'}, {'value': 0, 'label': 'Down'}])
btn('GEAR_REL', 'Gear handle release', click='gear:1', hold=600)
btn('GEAR_HORN', 'Gear horn off', click='pedestal:17', hold=600)
btn('GEAR_TEST', 'Gear lights test', set_id=69747, hold=1500)
sel('vc_parking_brake_knob', 'Parking brake', {0: 'Released', 1: 'Set'}, 70132)
sel('CM2_braketemp_knob1', 'Brake temperature selector', {i: f'Position {i + 1}' for i in range(4)}, 69983)
btn('BRAKE_TEMP_TEST', 'Brake temperature test', set_id=69982, hold=1500)
sel('vc_alt_gear_lever', 'Alternate gear lever', {0: 'Stowed', 1: 'Pulled'}, click='cockpit:42')
GEAR = {0: 'Out', 1: 'Red', 2: 'Green', 3: 'Red and green'}
lamp('gear_left_adv1', 'Left gear light', GEAR)
lamp('gear_center_adv1', 'Nose gear light', GEAR)
lamp('gear_right_adv1', 'Right gear light', GEAR)
lamp('gear_door_adv1', 'Gear door open')
lamp('wheel_not_turn_adv1', 'Wheel not turning')
lamp('CM2_braketemp_adv1', 'Brake overheat')

panel('Engine Instruments')
for v, l in (('l_reverse', 'Left reverse thrust'), ('r_reverse', 'Right reverse thrust'), ('l_unlock', 'Left reverser unlocked'), ('r_unlock', 'Right reverser unlocked')):
    lamp(f'eedp_{v}_adv1', l)
btn('FUEL_USED', 'Fuel flow or fuel used', click='eedp:1')
btn('FUEL_USED_RST', 'Fuel used reset', click='eedp:2')
lamp('eedp_fuel_used_adv1', 'Fuel used shown')
for v, l in (('oil35', 'oil pressure low'), ('oil40', 'oil pressure caution'), ('oil135', 'oil temperature caution'), ('oil165', 'oil temperature high')):
    lamp(f'esdp_{v}_adv1', f'Left engine {l}')
    lamp(f'esdp_{v}_adv2', f'Right engine {l}')

panel('Fire Handles')
btn('FIRE_L', 'Left engine fire handle: pull or stow', click='fire:0')
btn('FIRE_R', 'Right engine fire handle: pull or stow', click='fire:1')
value('fire_agent1_lever1', 'Left fire handle position, 0 is stowed')
value('fire_agent2_lever1', 'Right fire handle position, 0 is stowed')
lamp('fire_agent1_adv1', 'Left engine fire')
lamp('fire_agent2_adv1', 'Right engine fire')
lamp('Fire_agent_low1_light1', 'Agent 1 low')
lamp('Fire_agent_low2_light1', 'Agent 2 low')

# ------------------------------------------------------------------ pedestal
section('Pedestal')
panel('Flaps, Slats and Spoilers')
add('MDX_FLAP', 'Flap and slat lever', 'select', var='ped_flap_lever1', set=70002, special='flap', positions=[
    {'value': v, 'label': l, 'param': p} for p, v, l in (
        (0, 0, 'Up, slats retracted'), (1, 44, '0, slats extended'), (2, 59.53, '11'), (3, 65.11, '15'), (4, 83.22, '28'), (5, 99.94, '40'))])
add('MDX_SPOILER_ARM', 'Ground spoilers', 'select', var='ped_brake_lever2', special='spoiler',
    positions=[{'value': 25, 'label': 'Disarmed'}, {'value': 100, 'label': 'Armed'}])
add('MDX_SPDBRK', 'Speedbrake lever', 'select', var='ped_brake_lever1', special='speedbrake',
    positions=[{'value': 0, 'label': 'Retracted'}, {'value': 25, 'label': 'One quarter'}, {'value': 50, 'label': 'Half'}, {'value': 75, 'label': 'Three quarters'}, {'value': 100, 'label': 'Full'}])
lamp('esdp_to_adv1', 'Slats takeoff light')
lamp('esdp_land_adv1', 'Slats landing light')
lamp('esdp_auto_adv1', 'Slats auto light')
lamp('esdp_disag_adv1', 'Slats disagree light')

panel('Autobrake')
sel('ped_autobrake_knob1', 'Autobrake selector', {0: 'Takeoff', 1: 'Off', 2: 'Minimum', 3: 'Medium', 4: 'Maximum'}, 69989, {0: None, 1: 0, 2: 1, 3: 2, 4: 3}, click='pedestal:27', turn='wheel')
sel('ped_autobrake_switch1', 'Autobrake arm', {0: 'Disarmed', 1: 'Armed'}, 69988)
lamp('CM1_autobrake_adv1', 'Autobrake light')

panel('Fuel Levers and Crossfeeds')
sel('ped_fuelcut_lever1', 'Left engine fuel lever', {0: 'Off', 100: 'On'}, 70105, {0: 0, 100: 1}, click='pedestal:11')
sel('ped_fuelcut_lever2', 'Right engine fuel lever', {0: 'Off', 100: 'On'}, 70106, {0: 0, 100: 1}, click='pedestal:12')
sel('ped_fuel_xfeed_lever1', 'Fuel crossfeed', {0: 'Closed', 100: 'Open'}, 69776, {0: 0, 100: 1})
sel('ped_pneu_lever1', 'Left pneumatic crossfeed', {0: 'Closed', 100: 'Open'}, 69904, {100: 0, 0: 1})
sel('ped_pneu_lever2', 'Right pneumatic crossfeed', {0: 'Closed', 100: 'Open'}, 69905, {100: 0, 0: 1})
sel('ped_hydpower_lever1', 'Rudder hydraulic control lever', {0: 'Power', 100: 'Manual'}, 69775, {0: 0, 100: 1}, click='pedestal:2')

panel('Trim')
btn('TRIM_UP', 'Stabilizer trim nose up', click='k:ELEV_TRIM_UP')
btn('TRIM_DN', 'Stabilizer trim nose down', click='k:ELEV_TRIM_DN')
btn('ALT_TRIM_UP', 'Alternate stabilizer trim nose up', click='pedestal:18', turn='up')
btn('ALT_TRIM_DN', 'Alternate stabilizer trim nose down', click='pedestal:18', turn='down')
btn('RUD_R', 'Rudder trim right', click='pedestal:20', turn='up')
btn('RUD_L', 'Rudder trim left', click='pedestal:20', turn='down')
btn('AIL_R', 'Aileron trim right', click='pedestal:21', turn='up')
btn('AIL_L', 'Aileron trim left', click='pedestal:21', turn='down')
sel('ped_stabilizer_switch1', 'Stabilizer trim stop switch, left', {0: 'Normal', 1: 'Stop'}, click='pedestal:24')
sel('ped_stabilizer_switch2', 'Stabilizer trim stop switch, right', {0: 'Normal', 1: 'Stop'}, click='pedestal:25')

panel('Weather Radar')
btn('WX_PWR', 'Weather radar power', click='wxradar:0')
btn('WX_TEST', 'Weather radar test', click='wxradar:1')
for s, l, base, kb in ((1, 'Captain', 6, 2), (2, 'First officer', 11, 4)):
    for i, (n, w) in enumerate((('TFR', 'transfer'), ('WXT', 'weather and turbulence'), ('WX', 'weather'), ('MAP', 'map'), ('GCS', 'ground clutter suppression'))):
        btn(f'WX{s}_{n}', f'{l} {w}', click=f'wxradar:{base + i}')
    for n, w, e in (('GAIN', 'gain', kb), ('TILT', 'tilt', kb + 1)):
        btn(f'WX{s}_{n}_UP', f'{l} {w} up', click=f'wxradar:{e}', turn='up')
        btn(f'WX{s}_{n}_DN', f'{l} {w} down', click=f'wxradar:{e}', turn='down')

panel('Transponder and TCAS')
sel('radio_tcas_knob1', 'Transponder mode', {0: 'Test', 9: 'Standby', 12: 'Altitude off', 15: 'TA', 18: 'TA RA'}, 69780, {0: 1, 9: 2, 12: 3, 15: 4, 18: 5}, click='tcas:0')
sel('radio_tcas_knob2', 'Transponder system', {0: 'System 1', 4: 'System 2'}, 69779, {0: 0, 4: 2}, click='tcas:1')
btn('IDENT', 'Transponder ident', set_id=70069)
lamp('radio_tcas_adv3', 'Transponder fail light')

panel('ADF Receivers')
MODE = {2: 'ADF', 1: 'Antenna', 0: 'Off'}
sel('radio_ADF_switch2', 'ADF 1 mode', MODE, 69637, {0: 2, 1: 1, 2: 0}, click='radio:27')
sel('radio_ADF_switch3', 'ADF 2 mode', MODE, 69638, {0: 2, 1: 1, 2: 0}, click='radio:28')
btn('ADF1_TEST', 'ADF 1 test', click='radio:22', hold=1500)
btn('ADF2_TEST', 'ADF 2 test', click='radio:23', hold=1500)

AUDIO = ('VHF 1', 'VHF 2', 'VHF 3', 'HF 1', 'HF 2', 'Interphone', 'Public address')
for c, who in (('CM1', 'Captain'), ('CM2', 'First Officer')):
    panel(f'Audio {who}')
    for i, n in enumerate(AUDIO, 1):
        btn(f'{c}_MIC{i}', f'{n} microphone', click=f'{c}_audio:{i}')
        lamp(f'{c}_audio_mic_adv{i}', f'{n} microphone selected')
    for i in range(1, 12):
        knob(f'{c}_audio_speaker_switch{i}', f'{AUDIO[i - 1]} volume' if i <= 7 else f'Navigation receiver {i - 7} volume', f'{c}_audio:{7 + i}', top=10)
    btn(f'{c}_VOICE', 'Voice filter', click=f'{c}_audio:21')

if __name__ == '__main__':
    for c in controls:   # a position no command reaches is reached by the knob itself
        for p in c.get('positions', []):
            if 'param' in p and p['param'] is None:
                del p['param']
    if len(sys.argv) > 1:
        x = open(sys.argv[1], encoding='utf-8', errors='replace').read()
        names = set(re.findall(r'\w+', x))
        print('variables not in the aircraft:', [c['var'] for c in controls if c.get('var') and c['var'] not in names])
        used = {c['click'].split(':')[0] for c in controls if ':' in c.get('click', '') and not c['click'].startswith('k:')}
        # a spot is let go again only when the cockpit itself sends a release: exactly the buttons given a hold time
        release = set()
        for t, body in re.findall(r'<UseTemplate Name="MaddogX_Interact_(\w+?)_Template">(.*?)</UseTemplate>', x, re.S):
            e, v, mode = (re.search(r, body) for r in (r'<EVENT>(\d+)</EVENT>', r'<EVENT_VAR>(\w+)_event', r'<MOUSE_MODE>(\w+)'))
            if e and v and 'Hold' in (mode[1] if mode else t): release.add(f'{v[1]}:{e[1]}')
            release |= {f'{g}:{n or 0}' for n, g in re.findall(r'LeftRelease\S* scm[ip] 0 == if\{ \d+ (?:(\d+) \+ )?\((?:&gt;|>)L:(\w+)_event', body)}
        print('hold and release disagree:', [c['label'] for c in controls if c['kind'] == 'button' and 'set' not in c and 'turn' not in c
              and c.get('click') and not c['click'].startswith('k:') and ('hold' in c) != (c['click'] in release)])
        print('event groups not in the aircraft:', sorted(g for g in used if g + '_event' not in names))
    json.dump({'generator': 'tools/maddog-gen/generate.py', 'package_version': '2.1.283', 'sections': sections, 'controls': controls},
              open(OUT, 'w', encoding='utf-8', newline='\n'), indent=1, ensure_ascii=False)
    print(len(controls), 'controls,', sum(len(s['panels']) for s in sections), 'panels')
