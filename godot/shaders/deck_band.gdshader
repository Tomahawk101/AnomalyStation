// DEVIATION(DV821): a storey option's deck, a vertical band from the room's ceiling to the floor above wherever it is exposed (DeckBands.cs). Flat
// colours, lit by the light grid like the other world surfaces. INSTANCE_CUSTOM.x is the look (0 wall, 1 plating, 2 the floor's layers inside the glass);
// the instance colour is the wall's or the plating's.
shader_type spatial;
render_mode diffuse_burley, specular_disabled;

#include "res://shaders/light_grid.gdshaderinc"
#include "res://shaders/world_light.gdshaderinc"

// the band's height in metres, and whether it is drawn as two bands with a line at half its height (storeys C and B)
uniform float deck_metres = 0.75;
uniform bool two_bands = false;
// the thinnest a line is drawn, metres (DeckBands.LineMetres)
uniform float line_metres = 0.015;

varying vec3 v_world;
varying vec3 v_tint;
varying float v_look;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_tint = COLOR.rgb;
	v_look = INSTANCE_CUSTOM.x;
}

void fragment() {
	float up = 1.0 - UV.y; // 0 at the room's ceiling, 1 at the floor above
	float line = line_metres / deck_metres;
	vec3 c = v_tint;
	if (v_look > 1.5) // the ceiling plate, the dark deck and the floor plate
		c = up < 0.18 ? vec3(0.52, 0.53, 0.55) : up > 0.86 ? vec3(0.40, 0.41, 0.43) : vec3(0.07, 0.07, 0.08);
	else if (v_look < 0.5 && up > 1.0 - line) // a wall's seam at the floor above
		c *= 0.4;
	if (two_bands && abs(up - 0.5) < line * 0.5)
		c *= 0.35;
	ALBEDO = c;
	ROUGHNESS = 0.85;
	EMISSION = c * anomaly_grid_light(v_world);
	vec3 wn = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
	EMISSION += c * anomaly_sky_light(v_world, wn);
	anomaly_sun_share = anomaly_sun_share_at(v_world, wn, length(VERTEX));
}
