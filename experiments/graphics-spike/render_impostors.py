"""Renders one tree object of a .blend file from three directions onto transparent images.

Usage: blender -b tree.blend --disable-autoexec --python render_impostors.py -- OBJECT OUT_PREFIX
"""
import math
import sys

import bpy
from mathutils import Vector

name, prefix = sys.argv[sys.argv.index("--") + 1:][:2]
tree = bpy.data.objects[name]
scene = bpy.context.scene

for obj in scene.objects:
    obj.hide_render = obj is not tree
tree.hide_render = False

corners = [tree.matrix_world @ Vector(c) for c in tree.bound_box]
low = Vector(tuple(min(c[i] for c in corners) for i in range(3)))
high = Vector(tuple(max(c[i] for c in corners) for i in range(3)))
centre = (low + high) / 2
height = high.z - low.z
width = math.hypot(high.x - low.x, high.y - low.y)
size = max(height, width)

camera = bpy.data.cameras.new("impostor")
camera.type = "ORTHO"
camera.ortho_scale = size
camera_object = bpy.data.objects.new("impostor", camera)
scene.collection.objects.link(camera_object)
scene.camera = camera_object

# Even light from all sides: the game engine adds sun and shadow itself.
world = bpy.data.worlds.new("flat")
world.use_nodes = True
background = world.node_tree.nodes["Background"]
background.inputs["Color"].default_value = (1, 1, 1, 1)
background.inputs["Strength"].default_value = 1.1
scene.world = world

scene.render.engine = "CYCLES"
scene.cycles.samples = 24
scene.cycles.transparent_max_bounces = 64
scene.render.film_transparent = True
scene.render.resolution_x = scene.render.resolution_y = 1024
scene.render.image_settings.color_mode = "RGBA"
scene.view_settings.view_transform = "Standard"

for index, angle in enumerate((0, 60, 120)):
    direction = Vector((math.sin(math.radians(angle)), -math.cos(math.radians(angle)), 0))
    # The image's lower edge sits on the ground, so the billboard can be placed by its bottom.
    target = Vector((centre.x, centre.y, low.z + size / 2))
    camera_object.location = target + direction * 100
    camera_object.rotation_euler = (math.radians(90), 0, math.radians(angle))
    scene.render.filepath = f"{prefix}_{index}.png"
    bpy.ops.render.render(write_still=True)
print(f"SIZE {size:.2f}")
