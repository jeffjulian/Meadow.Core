import time

from arduino.app_utils import App

print("VENTUNO Q fireworks App Lab launcher is running.")


def loop():
    time.sleep(3600)


App.run(user_loop=loop)
