from setuptools import find_namespace_packages, setup

setup(
    name="cli-anything-revit",
    version="1.0.0",
    description="CLI-Anything harness for Autodesk Revit via reviewPlugIn MCP server",
    packages=find_namespace_packages(include=["cli_anything.*"]),
    package_data={
        "cli_anything.revit": ["skills/*.md"],
    },
    install_requires=[
        "click>=8.0",
    ],
    entry_points={
        "console_scripts": [
            "cli-anything-revit=cli_anything.revit.revit_cli:main",
        ],
    },
    python_requires=">=3.10",
)
